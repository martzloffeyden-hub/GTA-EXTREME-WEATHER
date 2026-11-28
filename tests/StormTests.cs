using System;
using ExtremeWeather;

internal static class StormTests
{
    private static int passed, failed;

    private static void Check(bool ok, string name)
    {
        if (ok) passed++;
        else { failed++; Console.WriteLine("FAIL " + name); }
    }

    private static int Main()
    {
        // ---- Saffir-Simpson / pressure
        Check(StormRules.Category(15f) == -1 && StormRules.Category(25f) == 0 && StormRules.Category(40f) == 1, "TS / cat 1");
        Check(StormRules.Category(55f) == 3 && StormRules.Category(65f) == 4 && StormRules.Category(80f) == 5, "major hurricanes");
        Check(StormRules.CategoryLabel(4).Contains("majeur") && !StormRules.CategoryLabel(1).Contains("majeur"), "major label");
        float p1 = StormRules.PressureHpa(36f), p5 = StormRules.PressureHpa(75f);
        Check(p1 > 970f && p1 < 995f, "cat 1 pressure ~980 hPa (" + p1.ToString("0") + ")");
        Check(p5 > 890f && p5 < 935f, "cat 5 pressure ~915 hPa (" + p5.ToString("0") + ")");
        Check(StormRules.LandfallDecay(60f, 6f) < 60f && StormRules.LandfallDecay(60f, 48f) < 20f, "storm weakens over land");
        Check(StormRules.LandfallDecay(60f, 0f) == 60f && StormRules.LandfallDecay(10f, 10f) == 10f, "decay bounds");

        // ---- wind field
        Check(StormRules.WindProfile(0f, 30f, 60f) == 0f, "calm at the very centre");
        Check(Math.Abs(StormRules.WindProfile(30f, 30f, 60f) - 60f) < .01f, "max wind at the eyewall");
        Check(StormRules.WindProfile(120f, 30f, 60f) < StormRules.WindProfile(60f, 30f, 60f), "wind drops outward");
        float gale = StormRules.GaleRadiusKm(60f, 30f);
        Check(Math.Abs(StormRules.WindProfile(gale, 30f, 60f) - 17f) < .5f, "gale radius at 17 m/s");
        float wx, wy;
        StormRules.WindVector(50f, 0f, 30f, 60f, 0f, 0f, 0f, out wx, out wy);
        Check(wy > 0f && wx < 0f, "counter-clockwise with inflow (east of centre blows north-west-ish)");
        float ex, ey, ox, oy;
        StormRules.WindVector(50f, 0f, 30f, 60f, 0f, 1f, 8f, out ex, out ey);
        StormRules.WindVector(-50f, 0f, 30f, 60f, 0f, 1f, 8f, out ox, out oy);
        Check(Math.Sqrt(ex * ex + ey * ey) > Math.Sqrt(ox * ox + oy * oy), "right of track is the dangerous side");
        StormRules.WindVector(0f, 0f, 30f, 60f, 0f, 1f, 8f, out wx, out wy);
        Check(wx == 0f && wy == 0f, "no wind exactly at the centre");

        // ---- rain and stages
        Check(StormRules.RainIntensity(5f, 0f, 30f) < .1f, "the eye is dry");
        Check(StormRules.RainIntensity(35f, 1f, 30f) == 1f, "eyewall torrential");
        Check(StormRules.RainIntensity(500f, 0f, 30f) == 0f, "far away: dry");
        float lo = 1f, hi = 0f;
        for (float a = 0f; a < 6.3f; a += .1f) { float q = StormRules.RainIntensity(150f, a, 30f); if (q < lo) lo = q; if (q > hi) hi = q; }
        Check(hi - lo > .3f, "outer rain bands with gaps");
        Check(StormRules.StageAt(10f, 30f, 200f, true, true) == Stage.Eye, "eye");
        Check(StormRules.StageAt(40f, 30f, 200f, true, true) == Stage.Eyewall && StormRules.StageAt(40f, 30f, 200f, false, true) == Stage.BackEyewall, "front and back eyewall");
        Check(StormRules.StageAt(150f, 30f, 200f, true, false) == Stage.OuterBands, "outer bands");
        Check(StormRules.StageAt(300f, 30f, 200f, true, false) == Stage.Warning && StormRules.StageAt(550f, 30f, 200f, true, false) == Stage.Watch, "warning then watch");
        Check(StormRules.StageAt(900f, 30f, 200f, true, false) == Stage.Formed, "far: just formed");
        Check(StormRules.StageAt(400f, 30f, 200f, false, true) == Stage.Aftermath, "gone: aftermath");

        // ---- coast
        float s1 = StormRules.SurgeMeters(35f, 20f, 30f), s5 = StormRules.SurgeMeters(75f, 20f, 30f);
        Check(s1 > 1f && s1 < 2.5f && s5 > 5f && s5 < 8f, "surge 1-2 m cat 1, 5-8 m cat 5");
        Check(StormRules.SurgeMeters(75f, 200f, 30f) < s5 / 5f, "surge fades away from the core");
        Check(StormRules.WaveIntensity(5f) == 0f && StormRules.WaveIntensity(80f) == 1f, "waves");
        Check(StormRules.VisualWind(100f) == 12f && StormRules.VisualWind(0f) == 0f, "GTA wind clamp");
        Check(!StormRules.PowerOut(45f, 10) && StormRules.PowerOut(45f, 60) && !StormRules.PowerOut(30f, 600), "grid failure");

        // ---- physics
        float v = 0f;
        for (int i = 0; i < 50; i++) v = StormRules.Relax(v, 30f, .1f, .5f);
        Check(Math.Abs(v - 30f) < .1f, "debris reaches wind speed");
        Check(StormRules.Relax(0f, 30f, .1f, 2f) < StormRules.Relax(0f, 30f, .1f, .5f), "heavier object lags");
        Check(StormRules.VehicleSideAccel(20f, 6f, 1500f) == 0f, "cars hold under 25 m/s");
        Check(StormRules.VehicleSideAccel(50f, 10f, 2200f) > StormRules.VehicleSideAccel(50f, 5f, 1600f), "vans catch more wind than cars");
        Check(StormRules.VehicleSideAccel(200f, 10f, 100f) <= 12f, "push capped");
        Check(StormRules.KnockdownChance(25f, .2f) == 0f && StormRules.KnockdownChance(60f, .2f) > StormRules.KnockdownChance(40f, .2f), "knockdown");
        Check(StormRules.WalkRate(50f, 1f) < 1f && StormRules.WalkRate(50f, -1f) == 1f && StormRules.WalkRate(80f, 1f) >= .55f, "walking into the wind");
        Check(StormRules.DebrisPerSecond(10f) == 0f && StormRules.DebrisPerSecond(70f) == 3f, "debris rate");

        // ---- tornadoes
        Check(StormRules.EfScale(20f) == -1 && StormRules.EfScale(30f) == 0 && StormRules.EfScale(55f) == 2 && StormRules.EfScale(95f) == 5, "EF scale");
        for (int ef = 0; ef <= 5; ef++)
            Check(StormRules.EfScale(StormRules.TornadoVmax(ef, .5)) == ef, "EF" + ef + " wind range");
        Check(StormRules.CoreRadiusM(5) > StormRules.CoreRadiusM(0), "big tornadoes are wide");
        int[] count = new int[6];
        Random r = new Random(9);
        for (int i = 0; i < 100000; i++) count[StormRules.PickEf(r.NextDouble())]++;
        Check(count[0] > count[1] && count[1] > count[2] && count[3] > count[4] && count[5] < 600, "EF climatology");
        for (int i = 0; i < 1000; i++) if (StormRules.PickHurricaneEf(r.NextDouble()) > 2) { Check(false, "hurricane tornadoes stay weak"); break; }
        float tx, ty, tz;
        StormRules.TornadoField(30f, 0f, 5f, 30f, 60f, out tx, out ty, out tz);
        Check(ty > 0f && tx < 0f && tz > 0f, "tornado spins counter-clockwise, sucks in, lifts");
        float cx, cy, cz;
        StormRules.TornadoField(0f, 0f, 5f, 30f, 60f, out cx, out cy, out cz);
        Check(cz > tz, "strongest updraft in the core");
        StormRules.TornadoField(5f, 0f, 150f, 30f, 60f, out tx, out ty, out tz);
        Check(tz < 0f, "debris thrown out at the top");
        Check(StormRules.TornadoLifetimeSec(5, 1) > StormRules.TornadoLifetimeSec(0, 0), "violent tornadoes last longer");

        // ---- season
        Check(StormRules.FormationChance(9) > StormRules.FormationChance(6) && StormRules.FormationChance(1) == 0f, "September peak, none in winter");
        for (int cat = 0; cat <= 5; cat++)
        {
            Check(StormRules.Category(StormRules.VmaxFor(cat, 0)) == cat && StormRules.Category(StormRules.VmaxFor(cat, .999)) == cat, "category " + cat + " wind range");
        }
        Check(StormRules.RmaxKm(5, .5) < StormRules.RmaxKm(0, .5), "stronger storms have tighter eyes");
        Check(StormRules.PickCategory(0) == 0 && StormRules.PickCategory(.9999) == 5, "category draw");
        Check(StormRules.Names2026.Length == 21, "21 names");
        Check(StormRules.Cardinal(1f, 1f) == "north-east" && StormRules.Cardinal(0f, -1f) == "south", "cardinal");

        // ---- real flooding: a sea rectangle spills inland but never into another rectangle
        var quads = new[] {
            new StormRules.WaterRect(0, 0, 100, 100),      // sea, land to the east (+X)
            new StormRules.WaterRect(250, 40, 300, 60),     // canal 150 m inland, across the path
            new StormRules.WaterRect(-100, 0, 0, 100),      // sea neighbour to the west
            new StormRules.WaterRect(90, -50, 120, 0) };    // right below the south edge
        StormRules.WaterRect e = StormRules.Extend(quads[0], 0, 400, quads, 0);
        Check(e.MaxX == 250 && e.MinX == 0 && e.MinY == 0 && e.MaxY == 100, "spill east stops at the canal (" + e.MaxX + ")");
        Check(StormRules.Extend(quads[0], 1, 400, quads, 0).MinX == 0, "no spill into the sea neighbour");
        Check(StormRules.Extend(quads[0], 2, 400, quads, 0).MaxY == 500, "free spill north = full reach");
        Check(StormRules.Extend(quads[0], 3, 400, quads, 0).MinY == 0, "south blocked by the quad below");
        Check(StormRules.Extend(new StormRules.WaterRect(32000, 0, 32700, 10), 0, 400, quads, -1).MaxX == 32767, "int16 limit kept");
        Check(StormRules.Approach(0f, 4f, .5f) == .5f && StormRules.Approach(3.9f, 4f, .5f) == 4f && StormRules.Approach(2f, 0f, .5f) == 1.5f, "sea level eases");

        // ---- palms
        Check(StormRules.PalmLean(10f, 45f) == 0f && StormRules.PalmLean(60f, 45f) == 45f, "palms: still in light wind, 45 deg in a major hurricane");
        Check(StormRules.PalmLean(40f, 45f) > 25f && StormRules.PalmLean(40f, 45f) < 35f, "palms: ~30 deg in a cat 1 (" + StormRules.PalmLean(40f, 45f).ToString("0") + ")");
        float ux = 0f, uy = 0f, uz = 1f;
        StormRules.TipToward(1f, 0f, 45f, ref ux, ref uy, ref uz);
        Check(Math.Abs(ux - .7071f) < .001f && Math.Abs(uy) < .001f && Math.Abs(uz - .7071f) < .001f, "trunk tips downwind (east)");
        float fx = 0f, fy = 1f, fz = 0f;
        StormRules.TipToward(0f, -1f, 30f, ref fx, ref fy, ref fz);
        Check(Math.Abs(fx * fx + fy * fy + fz * fz - 1f) < .001f && fz > .49f && fz < .51f, "rotation keeps length, forward tips up when wind blows south");
        float ax = 0f, ay = 1f, az = 0f;
        StormRules.TipToward(1f, 0f, 45f, ref ax, ref ay, ref az);
        Check(Math.Abs(ax) < .001f && Math.Abs(ay - 1f) < .001f && Math.Abs(az) < .001f, "rotation axis untouched");

        Console.WriteLine("passed=" + passed + " failed=" + failed);
        return failed == 0 ? 0 : 1;
    }
}
