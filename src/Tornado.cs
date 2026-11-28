using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace ExtremeWeather
{
    // Tornadoes rated on the Enhanced Fujita scale. The funnel is a stack of smoke columns on invisible
    // anchors that sway and lean; the air inside is a Rankine vortex with inflow and updraft, so cars,
    // people and debris are pulled in, spun around, lifted and thrown out at the top.
    public sealed partial class HurricaneScript
    {
        private sealed class Tornado
        {
            public Vector3 Base, Dir;
            public float Speed, Vmax, Rc, Ground;
            public int Ef, Born, LifeMs, NextGround, FarSince = -1;
            public bool Warned, Close;
            public Prop[] Anchors;
            public int[] Fx;
            public readonly List<Prop> Debris = new List<Prop>();
        }

        private const int Layers = 10;
        private readonly List<Tornado> tornadoes = new List<Tornado>();
        private bool tornadoesOn = true;
        private float bandTornadoPerMin = .25f, supercellPerDay = .04f;
        private int nextBandRoll, nextPhysics, demoEf, supercellUntil;

        private void LoadTornadoConfig(ScriptSettings c)
        {
            tornadoesOn = c.GetValue("Tornado", "Enabled", true);
            bandTornadoPerMin = StormRules.Clamp(c.GetValue<float>("Tornado", "HurricaneTornadoesPerMinute", .25f, System.Globalization.CultureInfo.InvariantCulture), 0f, 5f);
            supercellPerDay = StormRules.Clamp(c.GetValue<float>("Tornado", "SupercellChancePerDay", .04f, System.Globalization.CultureInfo.InvariantCulture), 0f, 1f);
        }

        // Spring and early summer: a severe thunderstorm can drop a tornado anywhere on the map.
        private void MaybeSupercell(int month, int now)
        {
            if (!tornadoesOn || month < 4 || month > 7 || rng.NextDouble() >= supercellPerDay) return;
            Ped me = Game.Player.Character;
            supercellUntil = now + 420000;
            Function.Call(Hash.SET_WEATHER_TYPE_OVERTIME_PERSIST, "THUNDER", 60f);
            SetFlag(WeatherFlag, true);
            Alert("~o~Severe thunderstorm warning~s~: rotating storm cell over the county, tornado risk.");
            SpawnTornado(me, StormRules.PickEf(rng.NextDouble()), Vector3.Zero, now);
        }

        private void DemoTornado(int now)
        {
            if (!tornadoesOn) return;
            int ef = demoEf % 6;
            demoEf++;
            Ped me = Game.Player.Character;
            Vector3 toward = -GameplayCamera.Direction;
            SpawnTornado(me, ef, new Vector3(toward.X, toward.Y, 0f), now, me.Position + GameplayCamera.Direction * 650f);
        }

        private void SpawnTornado(Ped me, int ef, Vector3 dir, int now)
        {
            double a = rng.NextDouble() * Math.PI * 2.0;
            float d = 700f + 600f * (float)rng.NextDouble();
            SpawnTornado(me, ef, dir, now, me.Position + new Vector3((float)Math.Cos(a) * d, (float)Math.Sin(a) * d, 0f));
        }

        private void SpawnTornado(Ped me, int ef, Vector3 dir, int now, Vector3 at)
        {
            if (tornadoes.Count >= 2) return;
            float gz;
            if (!World.GetGroundHeight(at + new Vector3(0f, 0f, 300f), out gz, GetGroundHeightMode.Normal)) return;
            OutputArgument wh = new OutputArgument();
            if (Function.Call<bool>(Hash.GET_WATER_HEIGHT_NO_WAVES, at.X, at.Y, gz + 2f, wh)) return; // over water it would be a waterspout
            Function.Call(Hash.REQUEST_NAMED_PTFX_ASSET, "core");
            int wait = Game.GameTime + 1500;
            while (!Function.Call<bool>(Hash.HAS_NAMED_PTFX_ASSET_LOADED, "core") && Game.GameTime < wait) Yield();
            Model anchor = new Model("prop_cs_cardbox_01");
            if (!anchor.IsInCdImage || !anchor.Request(1000)) return;

            Tornado t = new Tornado();
            t.Ef = ef;
            t.Vmax = StormRules.TornadoVmax(ef, rng.NextDouble());
            t.Rc = StormRules.CoreRadiusM(ef);
            t.Base = new Vector3(at.X, at.Y, gz);
            t.Ground = gz;
            // Tornadoes usually travel toward the north-east at 15-25 m/s.
            if (dir.Length() < .1f) dir = new Vector3(.6f, .8f, 0f);
            dir.Normalize();
            t.Dir = dir;
            t.Speed = 10f + 8f * (float)rng.NextDouble();
            t.Born = now;
            t.LifeMs = StormRules.TornadoLifetimeSec(ef, rng.NextDouble()) * 1000;
            t.Anchors = new Prop[Layers];
            t.Fx = new int[Layers];
            for (int i = 0; i < Layers; i++)
            {
                Prop p = Prop.Create(anchor, t.Base + new Vector3(0f, 0f, i * 15f), false, false);
                if (p == null) continue;
                Function.Call(Hash.SET_ENTITY_ALPHA, p, 0, false);
                p.IsCollisionEnabled = false;
                p.IsPositionFrozen = true;
                p.IsPersistent = true;
                t.Anchors[i] = p;
                Function.Call(Hash.USE_PARTICLE_FX_ASSET, "core");
                string fx = i == 0 ? "ent_amb_fbi_smoke_land_hvy" : "ent_amb_smoke_foundry";
                float scale = (t.Rc / 30f) * (i == 0 ? 2.2f : .9f + i * .28f);
                t.Fx[i] = Function.Call<int>(Hash.START_PARTICLE_FX_LOOPED_ON_ENTITY, fx, p, 0f, 0f, 0f, 0f, 0f, 0f, scale, false, false, false);
                if (i == 0) Function.Call(Hash.SET_PARTICLE_FX_LOOPED_COLOUR, t.Fx[i], .45f, .38f, .3f, false); // dirt and debris cloud
                else Function.Call(Hash.SET_PARTICLE_FX_LOOPED_COLOUR, t.Fx[i], .28f, .29f, .3f, false);
            }
            anchor.MarkAsNoLongerNeeded();
            tornadoes.Add(t);
            SetFlag(WeatherFlag, true);
            Log("TORNADO EF" + ef + " vmax=" + t.Vmax.ToString("0") + " rc=" + t.Rc + " at " + (int)t.Base.DistanceTo(me.Position) + "m");
        }

        private void UpdateTornadoes(Ped me, int now)
        {
            // Hurricane rain bands spin up short-lived tornadoes, mostly on the right front of the storm.
            if (tornadoesOn && active && !suspended && (stage == Stage.OuterBands || stage == Stage.Eyewall) && now >= nextBandRoll)
            {
                nextBandRoll = now + 60000;
                if (rng.NextDouble() < bandTornadoPerMin)
                    SpawnTornado(me, StormRules.PickHurricaneEf(rng.NextDouble()), new Vector3(windX, windY, 0f), now);
            }
            if (supercellUntil > 0 && now >= supercellUntil && tornadoes.Count == 0)
            {
                supercellUntil = 0;
                if (!active) { Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST); SetFlag(WeatherFlag, false); }
            }
            if (tornadoes.Count == 0) return;
            bool physics = now >= nextPhysics;
            if (physics) nextPhysics = now + 100;
            for (int k = tornadoes.Count - 1; k >= 0; k--)
            {
                Tornado t = tornadoes[k];
                float dt = Game.LastFrameTime;
                float age = (now - t.Born) / 1000f;
                // Track: drifts, wobbles a little.
                double turn = Math.Sin(age * .21 + t.Born) * .15 * dt;
                t.Dir = new Vector3(t.Dir.X * (float)Math.Cos(turn) - t.Dir.Y * (float)Math.Sin(turn), t.Dir.X * (float)Math.Sin(turn) + t.Dir.Y * (float)Math.Cos(turn), 0f);
                t.Base += t.Dir * t.Speed * dt;
                if (now >= t.NextGround)
                {
                    t.NextGround = now + 500;
                    float gz;
                    if (World.GetGroundHeight(t.Base + new Vector3(0f, 0f, 200f), out gz, GetGroundHeightMode.Normal)) t.Ground = gz;
                }
                t.Base.Z = t.Ground;
                for (int i = 0; i < Layers; i++)
                {
                    Prop p = t.Anchors[i];
                    if (p == null || !p.Exists()) continue;
                    float h = i * 15f;
                    float sway = t.Rc * .15f;
                    Vector3 lean = -t.Dir * h * .18f; // the top trails behind the base
                    p.PositionNoOffset = t.Base + lean + new Vector3((float)Math.Sin(age * .9 + i * .6) * sway, (float)Math.Cos(age * .7 + i * .5) * sway, h);
                }
                if (physics) TornadoPhysics(t, me, now);
                Warn(t, me, now);
                float dme = t.Base.DistanceTo(me.Position);
                if (dme > 1800f) { if (t.FarSince < 0) t.FarSince = now; } else t.FarSince = -1;
                if (now - t.Born > t.LifeMs || (t.FarSince >= 0 && now - t.FarSince > 30000))
                {
                    Dissipate(t);
                    tornadoes.RemoveAt(k);
                    if (!active && tornadoes.Count == 0 && supercellUntil == 0) SetFlag(WeatherFlag, false);
                }
            }
        }

        private void TornadoPhysics(Tornado t, Ped me, int now)
        {
            const float dt = .1f;
            float reach = t.Rc * 3f + 20f;
            Vector3 drift = t.Dir * t.Speed;
            if (t.Debris.Count < 10 && rng.NextDouble() < .3)
            {
                Model m = new Model(StreetDebris[rng.Next(StreetDebris.Length)]);
                if (m.IsInCdImage && m.Request(200))
                {
                    double a = rng.NextDouble() * Math.PI * 2.0;
                    Prop d = Prop.Create(m, t.Base + new Vector3((float)Math.Cos(a) * t.Rc * 1.2f, (float)Math.Sin(a) * t.Rc * 1.2f, 2f), true, false);
                    if (d != null) { Function.Call(Hash.ACTIVATE_PHYSICS, d); t.Debris.Add(d); }
                    m.MarkAsNoLongerNeeded();
                }
            }
            for (int i = t.Debris.Count - 1; i >= 0; i--)
            {
                Prop d = t.Debris[i];
                if (d == null || !d.Exists() || d.Position.DistanceTo(t.Base) > reach * 1.5f) { DropProp(d); t.Debris.RemoveAt(i); continue; }
                Pull(t, d, drift, .35f, dt);
            }
            int n = 0;
            foreach (Vehicle v in World.GetNearbyVehicles(t.Base, reach))
            {
                if (n++ >= 12) break;
                if (v == null || !v.Exists()) continue;
                Vehicle mine = me.CurrentVehicle;
                if (!playerAffected && mine != null && v.Handle == mine.Handle) continue;
                float mass = 1500f;
                try { HandlingData h = v.HandlingData; if (h != null && h.IsValid && h.Mass > 50f) mass = h.Mass; } catch { }
                float strength = Pull(t, v, drift, StormRules.Clamp(.8f * mass / 1500f, .6f, 3f), dt, 35f);
                if (strength > 0f && v.Position.DistanceTo2D(t.Base) < t.Rc * 1.3f && rng.NextDouble() < .06)
                {
                    Function.Call(Hash.SMASH_VEHICLE_WINDOW, v, rng.Next(8));
                    Function.Call(Hash.START_VEHICLE_ALARM, v);
                }
            }
            int k = 0;
            foreach (Ped p in World.GetNearbyPeds(t.Base, reach))
            {
                if (k++ >= 20) break;
                if (p == null || !p.Exists() || p.IsDead || !p.IsOnFoot) continue;
                if (p.IsPlayer && !playerAffected) continue;
                if (Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, p) != 0) continue;
                float dx = p.Position.X - t.Base.X, dy = p.Position.Y - t.Base.Y;
                float vx, vy, vz;
                StormRules.TornadoField(dx, dy, p.Position.Z - t.Base.Z, t.Rc, t.Vmax, out vx, out vy, out vz);
                if (vx * vx + vy * vy < 25f * 25f) continue;
                if (!p.IsRagdoll) Function.Call(Hash.SET_PED_TO_RAGDOLL, p, 3000, 6000, 0, false, false, false);
                Pull(t, p, drift, .7f, dt);
            }
            foreach (Prop p in World.GetNearbyProps(t.Base, Math.Min(reach, 60f)))
            {
                if (p == null || !p.Exists() || p.IsPositionFrozen || t.Debris.Contains(p)) continue;
                bool anchor = false;
                foreach (Prop a in t.Anchors) if (a != null && a.Handle == p.Handle) anchor = true;
                if (anchor) continue;
                Function.Call(Hash.ACTIVATE_PHYSICS, p);
                Pull(t, p, drift, .45f, dt);
            }
        }

        // Relax the entity's velocity toward the vortex air speed. Returns the air speed, 0 if too weak to move it.
        private float Pull(Tornado t, Entity e, Vector3 drift, float tau, float dt, float minAir = 15f)
        {
            Vector3 pos = e.Position;
            float vx, vy, vz;
            StormRules.TornadoField(pos.X - t.Base.X, pos.Y - t.Base.Y, pos.Z - t.Base.Z, t.Rc, t.Vmax, out vx, out vy, out vz);
            float air = (float)Math.Sqrt(vx * vx + vy * vy);
            if (air < minAir) return 0f;
            Vector3 v = e.Velocity;
            e.Velocity = new Vector3(StormRules.Relax(v.X, vx + drift.X, dt, tau), StormRules.Relax(v.Y, vy + drift.Y, dt, tau), StormRules.Relax(v.Z, vz, dt, tau));
            return air;
        }

        // Wireless emergency alert, as a real phone would get it.
        private void Warn(Tornado t, Ped me, int now)
        {
            Vector3 rel = me.Position - t.Base;
            float d = rel.Length();
            if (!t.Warned && d < 2500f)
            {
                t.Warned = true;
                string[] damage = { "damaged roofs, broken branches", "roofs torn off, cars overturned", "houses unroofed, trees uprooted, cars lifted",
                    "upper floors destroyed, trains overturned", "houses leveled, cars thrown", "total destruction, structures swept away" };
                Notification.PostTicker("~r~TORNADO WARNING~s~: tornado EF" + t.Ef + " confirmed, " + (d / 1000f).ToString("0.0") + " km to the " +
                    StormRules.Cardinal(-rel.X, -rel.Y) + ", heading " + StormRules.Cardinal(t.Dir.X, t.Dir.Y) + " at " + (int)(t.Speed * 3.6f) + " km/h. " +
                    damage[Math.Max(0, Math.Min(5, t.Ef))] + ". Take shelter in the basement or in a room without windows.", true, false);
            }
            bool close = d < 400f;
            if (close && (!t.Close || now % 3000 < 120)) GameplayCamera.Shake(CameraShake.Vibrate, StormRules.Clamp((400f - d) / 400f, .1f, 1f) * (.3f + .15f * t.Ef));
            t.Close = close;
        }

        private float NearTornadoRain()
        {
            Ped me = Game.Player.Character;
            foreach (Tornado t in tornadoes) if (t.Base.DistanceTo(me.Position) < 1000f) return 1f;
            return 0f;
        }

        private float NearTornadoWind()
        {
            Ped me = Game.Player.Character;
            float w = 0f;
            foreach (Tornado t in tornadoes)
            {
                float vx, vy, vz;
                Vector3 r = me.Position - t.Base;
                StormRules.TornadoField(r.X, r.Y, 0f, t.Rc, t.Vmax, out vx, out vy, out vz);
                w = Math.Max(w, (float)Math.Sqrt(vx * vx + vy * vy));
            }
            return w;
        }

        private string TornadoHud(Ped me)
        {
            Tornado best = null; float bd = 1e9f;
            foreach (Tornado t in tornadoes) { float d = t.Base.DistanceTo(me.Position); if (d < bd) { bd = d; best = t; } }
            if (best == null || bd > 3000f) return null;
            Vector3 rel = best.Base - me.Position;
            return "~r~TORNADO EF" + best.Ef + "~s~  " + (int)bd + " m to the " + StormRules.Cardinal(rel.X, rel.Y) + "  -  " + (int)(best.Vmax * 3.6f) + " km/h";
        }

        private void Dissipate(Tornado t)
        {
            for (int i = 0; i < Layers; i++)
            {
                if (t.Fx[i] != 0) Function.Call(Hash.STOP_PARTICLE_FX_LOOPED, t.Fx[i], false);
                Prop p = t.Anchors[i];
                if (p != null && p.Exists()) p.Delete();
            }
            foreach (Prop d in t.Debris) DropProp(d);
            t.Debris.Clear();
            Log("TORNADO EF" + t.Ef + " dissipated");
        }

        private void ClearTornadoes()
        {
            foreach (Tornado t in tornadoes) Dissipate(t);
            tornadoes.Clear();
            if (supercellUntil > 0) { supercellUntil = 0; Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST); }
        }
    }
}
