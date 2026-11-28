using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using GTA;
using GTA.Chrono;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using Keys = System.Windows.Forms.Keys;
using KeyEventArgs = System.Windows.Forms.KeyEventArgs;

namespace ExtremeWeather
{
    // Extreme Weather: hurricane season and tornadoes for Los Santos.
    // A named storm forms offshore, is tracked by advisories, makes landfall and weakens over land.
    // The wind at your position comes from a real vortex model (it calms in the eye and comes back
    // from the other side), with rain bands, storm surge, power cuts, evacuation jams, boarded shops,
    // flying debris and band tornadoes rated on the Enhanced Fujita scale.
    public sealed partial class HurricaneScript : Script
    {
        private const string IniPath = @"scripts\ExtremeWeather.ini";
        private const string LogPath = @"scripts\ExtremeWeather.log";
        // Read by Reality Engine V: it hands over weather/wind (and the crowd) while a storm runs.
        private const string WeatherFlag = "LS_WEATHER_OVERRIDE", CrowdFlag = "LS_POPULATION_OVERRIDE";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly Random rng = new Random();

        // ---- config
        private bool enabled = true, notify = true, hud = true, autoSeason = true, playerAffected = true;
        private float seasonMult = 1f, compression = 75f, startKm = 520f;
        private Keys stormKey = Keys.Control | Keys.N, tornadoKey = Keys.Control | Keys.B;

        // ---- storm (virtual km, Los Santos at the origin)
        private bool active, suspended, everClose;
        private string name = "";
        private int cat0, nameIndex;
        private float vmax0, vmax, rmax, gale, fwdKmh, cx, cy, dirX, dirY, hoursOverLand, speedUp = 1f;
        private Stage stage = Stage.None;
        private int startedAt, lastSimAt, nextBulletin, lastDay = -1, aftermathUntil;

        // ---- conditions at the player
        private float windX, windY, wind, rain, surge, distKm, gustMul = 1f;
        private int nextGust, gustUntil, secondsStrong, nextSecond, powerBackAt, nextWeatherAt;
        private bool powerOut;
        private string curWeather;
        private int nextSim, nextApply;

        private TextElement hud1, hud2, hud3, hud4;

        public HurricaneScript()
        {
            LoadConfig();
            nameIndex = rng.Next(StormRules.Names2026.Length);
            hud1 = Line(206f, .42f); hud2 = Line(228f, .33f); hud3 = Line(244f, .33f); hud4 = Line(260f, .33f);
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += (s, e) => { EndAll(true); };
            Log("INIT ExtremeWeather 1.0 compression=" + compression.ToString(Inv) + " season=" + autoSeason + " player=" + playerAffected);
        }

        // =================================================================== config
        private void LoadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                enabled = c.GetValue("General", "Enabled", true);
                notify = c.GetValue("General", "Notifications", true);
                hud = c.GetValue("General", "Hud", true);
                playerAffected = c.GetValue("General", "WindAffectsPlayer", true);
                autoSeason = c.GetValue("Season", "Enabled", true);
                seasonMult = StormRules.Clamp(c.GetValue<float>("Season", "FrequencyMultiplier", 1f, Inv), 0f, 20f);
                compression = StormRules.Clamp(c.GetValue<float>("Storm", "TimeCompression", 75f, Inv), 10f, 600f);
                startKm = StormRules.Clamp(c.GetValue<float>("Storm", "StartDistanceKm", 520f, Inv), 150f, 1200f);
                LoadForcesConfig(c);
                LoadCityConfig(c);
                LoadTornadoConfig(c);
                stormKey = ParseCombo(c.GetValue("Keys", "Hurricane", "Control+N"), stormKey);
                tornadoKey = ParseCombo(c.GetValue("Keys", "Tornado", "Control+B"), tornadoKey);
            }
            catch (Exception ex) { Log("CONFIG_ERROR " + ex.Message); }
        }

        private static Keys ParseCombo(string text, Keys fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            Keys r = Keys.None;
            foreach (string raw in text.Split('+'))
            {
                string t = raw.Trim();
                Keys k;
                if (t.Length == 0) continue;
                if (t.Equals("Control", StringComparison.OrdinalIgnoreCase) || t.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) r |= Keys.Control;
                else if (t.Equals("Shift", StringComparison.OrdinalIgnoreCase)) r |= Keys.Shift;
                else if (t.Equals("Alt", StringComparison.OrdinalIgnoreCase)) r |= Keys.Alt;
                else if (Enum.TryParse(t, true, out k)) r |= k;
                else return fallback;
            }
            return r == Keys.None ? fallback : r;
        }

        // =================================================================== loop
        private void OnTick(object sender, EventArgs e)
        {
            if (!enabled) return;
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            int now = Game.GameTime;
            try
            {
                if (Game.IsMissionActive)
                {
                    if ((active || tornadoes.Count > 0) && !suspended) Suspend(true);
                    Shield(me, false);
                    return;
                }
                if (suspended) Suspend(false);

                if (autoSeason && !active) SeasonTick(now);
                if (active)
                {
                    if (now >= nextSim) { float dt = Math.Min(1f, (now - lastSimAt) / 1000f); lastSimAt = now; nextSim = now + 250; Simulate(me, now, dt); }
                    if (now >= nextApply) { nextApply = now + 1000; ApplyWeather(now); Bulletins(now); }
                    Crowd(me, now);
                    FrameForces(me, now);
                    if (bendPalms) palms.Update(me.Position, windX, windY, now);
                    if (now >= nextForces) { nextForces = now + 200; Forces(me, now, .2f); City(me, now); }
                }
                UpdateTornadoes(me, now);
                Shield(me, !playerAffected && StormNear(me));
                DrawHud(me, now);
            }
            catch (Exception ex) { Log("TICK_ERROR " + ex.GetType().Name + " " + ex.Message + " @" + stage); nextSim = now + 2000; }
        }

        private void SeasonTick(int now)
        {
            GameClockDate d = GameClock.Today;
            if (d.DayOfYear == lastDay) return;
            bool first = lastDay < 0;
            lastDay = d.DayOfYear;
            if (first) return; // no storm out of nowhere at load
            if (rng.NextDouble() < StormRules.FormationChance(d.Month) * seasonMult) StartStorm(false, now);
            else MaybeSupercell(d.Month, now);
        }

        // =================================================================== storm
        private void StartStorm(bool manual, int now)
        {
            cat0 = StormRules.PickCategory(rng.NextDouble());
            vmax0 = StormRules.VmaxFor(cat0, rng.NextDouble());
            vmax = vmax0;
            rmax = StormRules.RmaxKm(cat0, rng.NextDouble());
            gale = StormRules.GaleRadiusKm(vmax, rmax);
            fwdKmh = 18f + 12f * (float)rng.NextDouble();
            // From the Pacific, south-west of the city, aimed at the coast with a miss distance:
            // sometimes the eye passes overhead, sometimes only the eyewall or the bands.
            float dist = manual ? Math.Min(startKm, gale + 260f) : startKm;
            double bearing = (200.0 + 40.0 * rng.NextDouble()) * Math.PI / 180.0;
            cx = (float)Math.Sin(bearing) * dist;
            cy = (float)Math.Cos(bearing) * dist;
            float px = -cy / dist, py = cx / dist;
            float miss = ((float)rng.NextDouble() - .5f) * 2f * rmax * 1.6f;
            float tx = px * miss - cx, ty = py * miss - cy, tl = (float)Math.Sqrt(tx * tx + ty * ty);
            dirX = tx / tl; dirY = ty / tl;
            name = StormRules.Names2026[nameIndex++ % StormRules.Names2026.Length];
            active = true; everClose = false; hoursOverLand = 0f; speedUp = 1f;
            stage = Stage.Formed; startedAt = now; lastSimAt = now; nextBulletin = now + 4000;
            powerOut = false; powerBackAt = 0; secondsStrong = 0; aftermathUntil = 0; curWeather = null;
            SetFlag(WeatherFlag, true);
            Alert("~b~National Hurricane Center~s~: formation of " + StormRules.CategoryLabel(StormRules.Category(vmax)) + " " + name.ToUpperInvariant() +
                " at " + (int)dist + " km to the " + StormRules.Cardinal(cx, cy) + " of Los Santos.");
            Log("STORM " + name + " cat" + cat0 + " vmax=" + vmax.ToString("0", Inv) + " rmax=" + rmax.ToString("0", Inv) + " fwd=" + fwdKmh.ToString("0", Inv) + " miss=" + miss.ToString("0", Inv));
        }

        private void Simulate(Ped me, int now, float dt)
        {
            float hours = dt * compression * speedUp / 3600f;
            cx += dirX * fwdKmh * hours;
            cy += dirY * fwdKmh * hours;
            // Past the coastline (the city) the storm is over land and starts to die.
            if (cx * dirX + cy * dirY > 0f) hoursOverLand += hours;
            vmax = StormRules.LandfallDecay(vmax0, hoursOverLand);
            gale = StormRules.GaleRadiusKm(vmax, rmax);

            float dx = me.Position.X / 1000f - cx, dy = me.Position.Y / 1000f - cy;
            distKm = (float)Math.Sqrt(dx * dx + dy * dy);
            bool approaching = dx * dirX + dy * dirY > 0f;
            if (distKm < gale) everClose = true;
            Stage s = StormRules.StageAt(distKm, rmax, gale, approaching, everClose);
            if (s != stage) OnStage(stage, s, now);
            stage = s;

            float wx, wy;
            StormRules.WindVector(dx, dy, rmax, vmax, dirX, dirY, fwdKmh / 3.6f, out wx, out wy);
            if (now >= nextGust) { gustUntil = now + 1500 + rng.Next(1500); nextGust = gustUntil + 3000 + rng.Next(6000); gustMul = StormRules.Gust(1f, rng.NextDouble()); }
            float g = now < gustUntil ? gustMul : 1f;
            windX = wx * g; windY = wy * g;
            wind = (float)Math.Sqrt(windX * windX + windY * windY);
            rain = StormRules.RainIntensity(distKm, (float)Math.Atan2(dy, dx), rmax);
            surge = approaching || distKm < 2f * rmax ? StormRules.SurgeMeters(vmax, distKm, rmax) : 0f;

            if (now >= nextSecond)
            {
                nextSecond = now + 1000;
                secondsStrong = wind >= 38f ? secondsStrong + 1 : 0;
                if (!powerOut && StormRules.PowerOut(wind, secondsStrong)) PowerCut(true);
            }
            if (stage == Stage.Aftermath)
            {
                if (aftermathUntil == 0) { aftermathUntil = now + aftermathMinutes * 60000; Aftermath(me); }
                if (powerOut && powerBackAt == 0) powerBackAt = now + 240000 + rng.Next(240000);
                if (powerOut && now >= powerBackAt) PowerCut(false);
                if (now >= aftermathUntil && !powerOut) EndStorm("dissipee");
            }
        }

        private void OnStage(Stage from, Stage to, int now)
        {
            int cat = StormRules.Category(vmax);
            switch (to)
            {
                case Stage.Watch:
                    Alert("~y~HURRICANE WATCH~s~ for Los Santos County: " + name + " could hit the coast within 48 h. Stock up on fuel, water, batteries, medication.");
                    break;
                case Stage.Warning:
                    Alert("~r~EMERGENCY ALERT - HURRICANE~s~: hurricane conditions expected. Mandatory evacuation of Vespucci, Del Perro, the canals and the port. Board up your windows.");
                    SetFlag(CrowdFlag, true);
                    break;
                case Stage.OuterBands:
                    Alert("First rain bands of " + name + " : violent gusts and downpours, stay indoors.");
                    break;
                case Stage.Eyewall:
                    Alert("~r~EYEWALL~s~: winds of " + Kmh(vmax) + " km/h. Move to a room without windows." + (surge > 1f ? " Surge of " + surge.ToString("0.0", Inv) + " m on the coast." : ""));
                    break;
                case Stage.Eye:
                    Alert("~b~You are in the eye of " + name + "~s~. The calm is a trap: the wind will come back from the other side, just as strong. Do not go out.");
                    break;
                case Stage.BackEyewall:
                    Alert("~r~Rear eyewall~s~: the wind comes back in the opposite direction.");
                    break;
                case Stage.Departing:
                    if (from == Stage.BackEyewall || from == Stage.Eyewall) Alert(name + " is moving away toward the " + StormRules.Cardinal(dirX, dirY) + ". Gusts are still dangerous.");
                    break;
            }
            Log("STAGE " + from + " -> " + to + " cat" + cat + " wind=" + wind.ToString("0", Inv));
        }

        private void PowerCut(bool on)
        {
            powerOut = on;
            World.Blackout = on;
            if (on)
            {
                int homes = (StormRules.Category(vmax0) + 1) * 180000 + rng.Next(90000);
                Alert("~o~Blackout~s~: " + homes.ToString("N0", CultureInfo.GetCultureInfo("en-US")) + " homes without electricity. Traffic lights are out.");
            }
            else Alert("LS Water & Power crews have restored the power.");
            Log("POWER " + (on ? "OUT" : "BACK"));
        }

        private void EndStorm(string why)
        {
            Log("STORM END " + name + " " + why);
            active = false;
            stage = Stage.None;
            RestoreWorld();
            CleanCity(false);
        }

        // =================================================================== weather on screen
        private void ApplyWeather(int now)
        {
            if (suspended) return;
            string w;
            if (stage == Stage.Eye) w = "CLEARING";
            else if (rain > .55f || wind > 26f) w = "THUNDER";
            else if (rain > .2f) w = "RAIN";
            else if (wind > 12f || stage == Stage.Warning || stage == Stage.Departing) w = "OVERCAST";
            else w = "CLOUDS";
            if (w != curWeather && now >= nextWeatherAt)
            {
                Function.Call(Hash.SET_WEATHER_TYPE_OVERTIME_PERSIST, w, 25f);
                curWeather = w;
                nextWeatherAt = now + 20000;
            }
            World.RainLevelOverride = Math.Max(rain, NearTornadoRain());
            World.WindSpeedOverride = StormRules.VisualWind(Math.Max(wind, NearTornadoWind()));
            if (rain > .7f && rng.NextDouble() < .12) Function.Call(Hash.FORCE_LIGHTNING_FLASH);

            float waves = StormRules.WaveIntensity(wind);
            Function.Call(Hash.WATER_OVERRIDE_SET_STRENGTH, waves > 0f ? 1f : 0f);
            Function.Call(Hash.WATER_OVERRIDE_SET_OCEANWAVEAMPLITUDE, waves * 3f);
            Function.Call(Hash.WATER_OVERRIDE_SET_SHOREWAVEAMPLITUDE, waves * 3f);
            Function.Call(Hash.WATER_OVERRIDE_SET_OCEANNOISEMINAMPLITUDE, waves * 1.5f);
            Function.Call(Hash.WATER_OVERRIDE_SET_RIPPLEDISTURB, waves);
            Function.Call(Hash.SET_DEEP_OCEAN_SCALER, 1f + 3f * waves);
        }

        private void RestoreWorld()
        {
            Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST);
            // shortcut: -1 is assumed to hand rain and wind back to the weather system.
            World.RainLevelOverride = -1f;
            World.WindSpeedOverride = -1f;
            Function.Call(Hash.WATER_OVERRIDE_SET_STRENGTH, 0f);
            Function.Call(Hash.RESET_DEEP_OCEAN_SCALER);
            if (powerOut) { World.Blackout = false; powerOut = false; }
            sea.Restore();
            seaRise = 0f;
            palms.Restore();
            Ped me = Game.Player.Character;
            if (me != null && me.Exists()) Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, me, 1f);
            SetFlag(WeatherFlag, tornadoes.Count > 0);
            SetFlag(CrowdFlag, false);
            curWeather = null;
        }

        private void Suspend(bool on)
        {
            suspended = on;
            if (on) { RestoreWorld(); ClearForces(); Log("SUSPENDED mission"); }
            else { lastSimAt = Game.GameTime; if (active) SetFlag(WeatherFlag, true); Log("RESUMED"); }
        }

        private void EndAll(bool hard)
        {
            if (active) { active = false; RestoreWorld(); }
            Shield(Game.Player.Character, false);
            ClearForces();
            CleanCity(hard);
            ClearTornadoes();
            SetFlag(WeatherFlag, false);
            SetFlag(CrowdFlag, false);
        }

        private static void SetFlag(string key, bool on)
        {
            try { AppDomain.CurrentDomain.SetData(key, on); } catch { }
        }

        // =================================================================== bulletins & HUD
        private void Bulletins(int now)
        {
            if (stage == Stage.Aftermath || stage == Stage.None || now < nextBulletin) return;
            nextBulletin = now + (stage == Stage.Formed || stage == Stage.Watch ? 120000 : 90000);
            int cat = StormRules.Category(vmax);
            Alert("~b~NHC~s~ - " + StormRules.CategoryLabel(cat) + " " + name + " : winds " + Kmh(vmax) + " km/h, " +
                (int)StormRules.PressureHpa(vmax) + " hPa, " + (int)Math.Sqrt(cx * cx + cy * cy) + " km to the " + StormRules.Cardinal(cx, cy) +
                ", heading " + StormRules.Cardinal(dirX, dirY) + " at " + (int)fwdKmh + " km/h.");
        }

        private static string Kmh(float ms) { return ((int)(ms * 3.6f)).ToString(); }

        private void Alert(string text)
        {
            if (notify) Notification.PostTicker(text, true, false);
            Log("ALERT " + text);
        }

        private static TextElement Line(float y, float scale)
        {
            return new TextElement("", new PointF(18f, y), scale, Color.FromArgb(235, 240, 240, 240), GTA.UI.Font.ChaletLondon, Alignment.Left, true, true);
        }

        private void DrawHud(Ped me, int now)
        {
            if (!hud || suspended) return;
            string tw = TornadoHud(me);
            if (!active && tw == null) return;
            if (active && stage != Stage.Aftermath)
            {
                int cat = StormRules.Category(vmax);
                hud1.Caption = (cat >= 3 ? "~r~" : (cat >= 1 ? "~o~" : "~y~")) + name.ToUpperInvariant() + "~s~  " + StormRules.CategoryLabel(cat) + "  " + (int)StormRules.PressureHpa(vmax) + " hPa";
                hud1.Draw();
                hud2.Caption = "Wind " + Kmh(wind) + " km/h  -  rain " + (int)(rain * 100) + " %" + (surge > .5f ? "  -  surge " + surge.ToString("0.0", Inv) + " m" : "");
                hud2.Draw();
                float hoursToEye = Math.Max(0f, distKm - rmax) / Math.Max(1f, fwdKmh);
                int realMin = (int)(hoursToEye * 3600f / (compression * speedUp) / 60f);
                hud3.Caption = StageText() + (stage <= Stage.OuterBands && stage >= Stage.Formed ? "  -  eye in ~" + realMin + " min" : "") + (speedUp > 1f ? "  ~b~x" + (int)speedUp + "~s~" : "");
                hud3.Draw();
                if (wind > 18f) { hud4.Caption = playerSheltered ? "~g~Sheltered from the wind~s~" : "~r~Exposed to the wind~s~"; hud4.Draw(); }
            }
            if (tw != null) { hud4.Caption = tw; hud4.Draw(); }
        }

        private string StageText()
        {
            switch (stage)
            {
                case Stage.Formed: return "Forming offshore";
                case Stage.Watch: return "Hurricane watch";
                case Stage.Warning: return "~r~Hurricane warning - evacuation~s~";
                case Stage.OuterBands: return "Rain bands";
                case Stage.Eyewall: return "~r~EYEWALL~s~";
                case Stage.Eye: return "~b~EYE OF THE STORM~s~";
                case Stage.BackEyewall: return "~r~REAR EYEWALL~s~";
                case Stage.Departing: return "The storm is moving away";
                default: return "After the storm";
            }
        }

        // =================================================================== keys
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!enabled) return;
            int now = Game.GameTime;
            if (e.KeyData == stormKey)
            {
                if (!active) StartStorm(true, now);
                else if (speedUp == 1f) { speedUp = 6f; Notification.PostTicker("Hurricane ~b~sped up x6~s~ (Ctrl+N again = end the storm).", false, false); }
                else { speedUp = 1f; EndStorm("stopped by the player"); Notification.PostTicker("Storm over.", false, false); }
            }
            else if (e.KeyData == tornadoKey) DemoTornado(now);
        }

        private static void Log(string line)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("s", Inv) + " " + line + Environment.NewLine); }
            catch { }
        }
    }
}
