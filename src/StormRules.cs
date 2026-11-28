using System;

namespace ExtremeWeather
{
    public enum Stage { None, Formed, Watch, Warning, OuterBands, Eyewall, Eye, BackEyewall, Departing, Aftermath }

    // Pure meteorology and physics (no GTA types) so they can be unit tested outside the game.
    // Units: wind in m/s, distances in km for the hurricane, metres for tornadoes.
    public static class StormRules
    {
        public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

        // ------------------------------------------------------------------ Saffir-Simpson
        // -1 depression, 0 tropical storm, 1..5 hurricane categories (1-minute sustained wind).
        public static int Category(float vmax)
        {
            if (vmax < 18f) return -1;
            if (vmax < 33f) return 0;
            if (vmax < 43f) return 1;
            if (vmax < 50f) return 2;
            if (vmax < 58f) return 3;
            if (vmax < 70f) return 4;
            return 5;
        }

        public static string CategoryLabel(int cat)
        {
            if (cat < 0) return "tropical depression";
            if (cat == 0) return "tropical storm";
            return "hurricane category " + cat + (cat >= 3 ? " (majeur)" : "");
        }

        // Atkinson-Holliday wind-pressure relationship: Vmax(kt) = 6.7 (1010 - Pc)^0.644.
        public static float PressureHpa(float vmax)
        {
            double kt = vmax * 1.94384;
            return (float)(1010.0 - Math.Pow(kt / 6.7, 1.0 / 0.644));
        }

        // Kaplan-DeMaria inland decay: V(t) = Vb + (V0 - Vb) e^(-a t), Vb = 26.7 kt, a = 0.095 /h.
        public static float LandfallDecay(float v0, float hoursOverLand)
        {
            const float vb = 13.74f;
            if (hoursOverLand <= 0f || v0 <= vb) return v0;
            return vb + (v0 - vb) * (float)Math.Exp(-.095 * hoursOverLand);
        }

        // ------------------------------------------------------------------ wind field
        // Modified Rankine vortex: linear inside the radius of maximum wind, decays outside.
        public static float WindProfile(float rKm, float rmaxKm, float vmax)
        {
            if (rKm <= 0f || rmaxKm <= 0f) return 0f;
            if (rKm < rmaxKm) return vmax * rKm / rmaxKm;
            return vmax * (float)Math.Pow(rmaxKm / rKm, .5);
        }

        // Radius where the wind drops to gale force (17 m/s).
        public static float GaleRadiusKm(float vmax, float rmaxKm)
        {
            if (vmax <= 17f) return rmaxKm;
            return Clamp(rmaxKm * (vmax / 17f) * (vmax / 17f), rmaxKm, 600f);
        }

        // Wind at a point (dx, dy = point minus storm centre, km). Northern hemisphere: counter-clockwise,
        // spiralling 20 degrees inward, stronger on the right of the track where the storm's motion adds up.
        public static void WindVector(float dxKm, float dyKm, float rmaxKm, float vmax, float trackX, float trackY, float forwardMs, out float wx, out float wy)
        {
            float r = (float)Math.Sqrt(dxKm * dxKm + dyKm * dyKm);
            if (r < .001f) { wx = 0f; wy = 0f; return; }
            float v = WindProfile(r, rmaxKm, vmax);
            float tx = -dyKm / r, ty = dxKm / r;           // tangential, counter-clockwise
            float rx = -dxKm / r, ry = -dyKm / r;          // radial, toward the centre
            const float inflow = .342f, along = .940f;     // sin/cos 20 degrees
            wx = v * (along * tx + inflow * rx);
            wy = v * (along * ty + inflow * ry);
            float tl = (float)Math.Sqrt(trackX * trackX + trackY * trackY);
            if (tl > .001f && v > 1f)
            {
                float share = v / Math.Max(vmax, 1f);
                wx += .5f * forwardMs * share * trackX / tl;
                wy += .5f * forwardMs * share * trackY / tl;
            }
        }

        // Rain: eye almost dry, eyewall torrential, spiral outer bands with gaps, nothing far away.
        public static float RainIntensity(float rKm, float thetaRad, float rmaxKm)
        {
            if (rmaxKm <= 0f) return 0f;
            float x = rKm / rmaxKm;
            if (x < .5f) return .05f;
            if (x < 1.6f) return 1f;
            if (x > 12f) return 0f;
            double band = .5 + .5 * Math.Cos(2.0 * (thetaRad - 2.5 * Math.Log(x)));
            float envelope = 1f - (x - 1.6f) / 10.4f;
            return Clamp((float)(.15 + .85 * band * band) * envelope, 0f, 1f);
        }

        public static Stage StageAt(float rKm, float rmaxKm, float galeKm, bool approaching, bool everClose)
        {
            if (rKm < .6f * rmaxKm) return Stage.Eye;
            if (rKm < 1.6f * rmaxKm) return approaching ? Stage.Eyewall : Stage.BackEyewall;
            if (rKm < galeKm) return approaching ? Stage.OuterBands : Stage.Departing;
            if (!approaching) return everClose ? Stage.Aftermath : Stage.Departing;
            if (rKm < galeKm + 250f) return Stage.Warning;
            if (rKm < galeKm + 450f) return Stage.Watch;
            return Stage.Formed;
        }

        // Peak storm surge (m) on an exposed coast: ~1.3 m for a weak cat 1, ~6 m for a cat 5.
        public static float SurgeMeters(float vmax, float rKm, float rmaxKm)
        {
            float peak = .0012f * vmax * vmax;
            if (rKm <= rmaxKm) return peak;
            return peak * (float)Math.Exp(-(rKm - rmaxKm) / (2f * rmaxKm));
        }

        public static float WaveIntensity(float wind) { return Clamp((wind - 10f) / 45f, 0f, 1f); }

        // GTA wind visual (trees, flags, rain angle) maxes out at 12.
        public static float VisualWind(float wind) { return Clamp(wind / 45f * 12f, 0f, 12f); }

        // Grid failure: sustained hurricane wind for a while takes the lines down.
        public static bool PowerOut(float wind, int secondsAbove) { return wind >= 38f && secondsAbove >= 45; }

        // ------------------------------------------------------------------ physics
        // Velocity relaxing toward the air speed: aerodynamic drag with time constant tau.
        public static float Relax(float v, float target, float dt, float tau)
        {
            if (tau <= 0f) return target;
            return v + (target - v) * (1f - (float)Math.Exp(-dt / tau));
        }

        // Side push on a car: 0.5 rho Cd A v^2 / m, a third of it left after tyre grip.
        public static float VehicleSideAccel(float wind, float areaM2, float massKg)
        {
            if (massKg <= 0f || wind < 25f) return 0f;
            return Clamp(.6f * areaM2 * wind * wind / massKg * .35f, 0f, 12f);
        }

        // Chance per tick that a gust knocks over a person standing in the open.
        public static float KnockdownChance(float wind, float dt) { return wind < 30f ? 0f : Clamp((wind - 30f) / 40f * dt, 0f, 1f); }

        // Walking into the wind: slower and slower.
        public static float WalkRate(float wind, float headwind)
        {
            if (wind < 20f || headwind <= 0f) return 1f;
            return Clamp(1f - (wind - 20f) / 60f * headwind, .55f, 1f);
        }

        // Debris torn loose per second around the player.
        public static float DebrisPerSecond(float wind) { return wind < 18f ? 0f : Clamp((wind - 18f) / 10f, 0f, 3f); }

        public static float Gust(float wind, double roll) { return wind * (1f + .3f * (float)roll); }

        // ------------------------------------------------------------------ tornadoes (Enhanced Fujita)
        private static readonly float[] EfLow = { 29f, 38f, 49f, 60f, 74f, 90f };
        private static readonly float[] EfHigh = { 38f, 49f, 60f, 74f, 90f, 120f };
        private static readonly float[] CoreRadius = { 15f, 25f, 35f, 50f, 70f, 100f };

        public static int EfScale(float vmax)
        {
            if (vmax < 29f) return -1;
            for (int i = 5; i >= 0; i--) if (vmax >= EfLow[i]) return i;
            return 0;
        }

        public static float TornadoVmax(int ef, double roll)
        {
            ef = ef < 0 ? 0 : (ef > 5 ? 5 : ef);
            return EfLow[ef] + (EfHigh[ef] - EfLow[ef]) * (float)roll;
        }

        public static float CoreRadiusM(int ef) { return CoreRadius[ef < 0 ? 0 : (ef > 5 ? 5 : ef)]; }

        // US climatology: EF0 55 %, EF1 28 %, EF2 11 %, EF3 4.5 %, EF4 1.3 %, EF5 0.2 %.
        public static int PickEf(double roll)
        {
            double[] c = { .55, .83, .94, .985, .998, 1.0 };
            for (int i = 0; i < c.Length; i++) if (roll < c[i]) return i;
            return 5;
        }

        // Tornadoes spun up by a hurricane's rain bands are short and weak.
        public static int PickHurricaneEf(double roll) { return roll < .5 ? 0 : (roll < .85 ? 1 : 2); }

        public static int TornadoLifetimeSec(int ef, double roll) { return 90 + Math.Max(0, ef) * 60 + (int)(120 * roll); }

        // Air velocity inside a tornado at (dx, dy) metres from the axis, dz metres above its base.
        public static void TornadoField(float dx, float dy, float dz, float rc, float vmax, out float vx, out float vy, out float vz)
        {
            float r = (float)Math.Sqrt(dx * dx + dy * dy);
            if (r < .01f) { vx = 0f; vy = 0f; vz = vmax * .55f; return; }
            float vt = r < rc ? vmax * r / rc : vmax * (float)Math.Pow(rc / r, .8);
            float tx = -dy / r, ty = dx / r, rx = -dx / r, ry = -dy / r;
            float inflow = .35f * vt;
            vx = vt * tx + inflow * rx;
            vy = vt * ty + inflow * ry;
            float up = vmax * .55f * (float)Math.Exp(-(r / rc) * (r / rc));
            vz = dz < 120f ? up : -.5f * up; // past the top of the debris column, things get flung out and fall
        }

        // ------------------------------------------------------------------ season
        // Formation chance per game day (Atlantic season, peak in September).
        public static float FormationChance(int month)
        {
            switch (month)
            {
                case 6: return .03f;
                case 7: return .05f;
                case 8: return .12f;
                case 9: return .15f;
                case 10: return .08f;
                case 11: return .03f;
                default: return 0f;
            }
        }

        // Landfalling intensity mix.
        public static int PickCategory(double roll)
        {
            double[] c = { .45, .67, .80, .90, .97, 1.0 };
            for (int i = 0; i < c.Length; i++) if (roll < c[i]) return i;
            return 5;
        }

        private static readonly float[] CatLow = { 18f, 33f, 43f, 50f, 58f, 70f };
        private static readonly float[] CatHigh = { 32f, 42f, 49f, 57f, 69f, 82f };

        public static float VmaxFor(int cat, double roll)
        {
            cat = cat < 0 ? 0 : (cat > 5 ? 5 : cat);
            return CatLow[cat] + (CatHigh[cat] - CatLow[cat]) * (float)roll;
        }

        // Stronger storms have tighter cores.
        public static float RmaxKm(int cat, double roll)
        {
            float lo = 50f - 7f * Math.Max(0, cat), hi = 80f - 11f * Math.Max(0, cat);
            return lo + (hi - lo) * (float)roll;
        }

        public static readonly string[] Names2026 =
        {
            "Arthur", "Bertha", "Cristobal", "Dolly", "Edouard", "Fay", "Gonzalo", "Hanna", "Isaias", "Josephine", "Kyle",
            "Leah", "Marco", "Nana", "Omar", "Paulette", "Rene", "Sally", "Teddy", "Vicky", "Wilfred"
        };

        // ------------------------------------------------------------------ real flooding
        // GTA's water is a list of axis-aligned rectangles (whole metres). The surge pushes the edge
        // of a coastal rectangle inland by up to `reach`, stopping where another rectangle starts.
        public struct WaterRect
        {
            public int MinX, MinY, MaxX, MaxY;
            public WaterRect(int minX, int minY, int maxX, int maxY) { MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY; }
        }

        // side: 0 = +X, 1 = -X, 2 = +Y, 3 = -Y. `all` holds every rectangle (index `self` is q).
        public static WaterRect Extend(WaterRect q, int side, int reach, WaterRect[] all, int self)
        {
            int limit = side == 0 ? q.MaxX + reach : side == 1 ? q.MinX - reach : side == 2 ? q.MaxY + reach : q.MinY - reach;
            for (int i = 0; i < all.Length; i++)
            {
                if (i == self) continue;
                WaterRect o = all[i];
                bool across = side < 2 ? o.MinY < q.MaxY && o.MaxY > q.MinY : o.MinX < q.MaxX && o.MaxX > q.MinX;
                if (!across) continue;
                if (side == 0 && o.MaxX > q.MaxX && o.MinX < limit) limit = Math.Max(q.MaxX, o.MinX);
                else if (side == 1 && o.MinX < q.MinX && o.MaxX > limit) limit = Math.Min(q.MinX, o.MaxX);
                else if (side == 2 && o.MaxY > q.MaxY && o.MinY < limit) limit = Math.Max(q.MaxY, o.MinY);
                else if (side == 3 && o.MinY < q.MinY && o.MaxY > limit) limit = Math.Min(q.MinY, o.MaxY);
            }
            limit = Math.Max(-32767, Math.Min(32767, limit)); // quads are int16 in memory
            if (side == 0) q.MaxX = limit; else if (side == 1) q.MinX = limit; else if (side == 2) q.MaxY = limit; else q.MinY = limit;
            return q;
        }

        // Sea level follows the surge slowly: about 4 m in 100 s at the default compression.
        public static float Approach(float cur, float target, float maxStep)
        {
            return Math.Abs(target - cur) <= maxStep ? target : cur + Math.Sign(target - cur) * maxStep;
        }

        // ------------------------------------------------------------------ palms in the wind
        // Lean of a palm (degrees): nothing below a gale, ~30 in a cat 1, `maxDeg` from 55 m/s (cat 3+).
        public static float PalmLean(float wind, float maxDeg)
        {
            float t = Clamp((wind - 15f) / 40f, 0f, 1f);
            return maxDeg * t * t * (3f - 2f * t);
        }

        // Rodrigues rotation of (x, y, z) about the horizontal axis that tips "up" toward (dx, dy).
        public static void TipToward(float dx, float dy, float deg, ref float x, ref float y, ref float z)
        {
            float l = (float)Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-4f) return;
            float kx = -dy / l, ky = dx / l;
            double a = deg * Math.PI / 180.0;
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a), dot = kx * x + ky * y;
            float nx = x * c + ky * z * s + kx * dot * (1f - c);
            float ny = y * c - kx * z * s + ky * dot * (1f - c);
            float nz = z * c + (kx * y - ky * x) * s;
            x = nx; y = ny; z = nz;
        }

        public static string Cardinal(float dx, float dy)
        {
            if (dx * dx + dy * dy < 1e-6f) return "unknown";
            double a = Math.Atan2(dx, dy) * 180.0 / Math.PI;
            if (a < 0) a += 360.0;
            string[] n = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            return n[(int)((a + 22.5) / 45.0) % 8];
        }
    }
}
