using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;
using GTA.Native;

namespace ExtremeWeather
{
    // Real storm surge: the sea itself rises and spills into the low streets.
    // GTA keeps its water (water.xml) in memory as an array of 28-byte rectangles with a height each.
    // The pattern and layout come from FiveM's runtime water natives (WaterExtraNatives.cpp, used by
    // its SET_WATER_QUAD_LEVEL / SET_WATER_QUAD_BOUNDS). Nothing is written until the array passes
    // every check below, and every byte changed is put back when the storm ends or the script stops.
    internal sealed class SeaLevel
    {
        private const string Pattern = "83 F9 04 75 ? 48 8B 0D ? ? ? ? E8 ? ? ? ? 48 8B 0D";
        private const int QuadSize = 28, LevelOffset = 20;

        private readonly Action<string> log;
        private IntPtr array, data;
        private int count;
        private bool failed, extended;
        private StormRules.WaterRect[] orig, cur;
        private float[] origLevel;
        private bool[] ocean;
        private float applied;
        private Vector3 extendedAt;

        public SeaLevel(Action<string> log) { this.log = log; }

        public float Rise { get { return applied; } }

        // rise: metres above normal sea level. reach: how far (m) the sea may run inland near `me`.
        public void Apply(float rise, Vector3 me, int reach)
        {
            if (!Init() || !Unchanged()) return;
            if (rise > .3f && reach > 0 && (!extended || me.DistanceTo2D(extendedAt) > 300f)) ExtendNear(me, reach);
            else if (rise <= .05f && extended) WriteBounds(orig);
            if (Math.Abs(rise - applied) < .01f) return;
            for (int i = 0; i < count; i++) if (ocean[i]) WriteLevel(i, origLevel[i] + rise);
            applied = rise;
        }

        public void Restore()
        {
            if (data == IntPtr.Zero || (applied == 0f && !extended)) return;
            if (Unchanged())
            {
                WriteBounds(orig);
                for (int i = 0; i < count; i++) if (ocean[i]) WriteLevel(i, origLevel[i]);
                log("SEA restored");
            }
            applied = 0f;
        }

        // ------------------------------------------------------------------ find and validate
        private bool Init()
        {
            if (failed) return false;
            if (data != IntPtr.Zero) return true;
            try
            {
                IntPtr loc = Game.FindPattern(Pattern, IntPtr.Zero);
                if (loc == IntPtr.Zero) return Fail("pattern not found (game build changed)");
                IntPtr arr = loc + 12 + Marshal.ReadInt32(loc + 8);
                if (!Mem(arr, 12, false)) return Fail("array header not readable");
                IntPtr d = Marshal.ReadIntPtr(arr);
                int n = (ushort)Marshal.ReadInt16(arr + 8), cap = (ushort)Marshal.ReadInt16(arr + 10);
                if (n < 50 || n > 8000 || cap < n || !Mem(d, n * QuadSize, true)) return Fail("bad array n=" + n + " cap=" + cap);

                byte[] raw = new byte[n * QuadSize];
                Marshal.Copy(d, raw, 0, raw.Length);
                var r = new StormRules.WaterRect[n];
                var lv = new float[n];
                var oc = new bool[n];
                int bad = 0, sea = 0;
                for (int i = 0; i < n; i++)
                {
                    int o = i * QuadSize;
                    r[i] = new StormRules.WaterRect(BitConverter.ToInt16(raw, o), BitConverter.ToInt16(raw, o + 2), BitConverter.ToInt16(raw, o + 4), BitConverter.ToInt16(raw, o + 6));
                    lv[i] = BitConverter.ToSingle(raw, o + LevelOffset);
                    if (r[i].MinX >= r[i].MaxX || r[i].MinY >= r[i].MaxY || float.IsNaN(lv[i]) || lv[i] < -100f || lv[i] > 1500f) bad++;
                    else if (Math.Abs(lv[i]) < .5f) { oc[i] = true; sea++; }
                }
                if (bad > n / 50 || sea < n / 4) return Fail("quads do not look like water n=" + n + " bad=" + bad + " sea=" + sea);

                // Cross-check with the game's own water query on a few sea rectangles.
                int asked = 0, agree = 0;
                for (int i = 0; i < n && asked < 12; i += Math.Max(1, n / 12))
                {
                    if (!oc[i]) continue;
                    asked++;
                    float x = (r[i].MinX + r[i].MaxX) * .5f, y = (r[i].MinY + r[i].MaxY) * .5f;
                    OutputArgument h = new OutputArgument();
                    if (Function.Call<bool>(Hash.GET_WATER_HEIGHT_NO_WAVES, x, y, lv[i] + 50f, h) && Math.Abs(h.GetResult<float>() - lv[i]) < 1f) agree++;
                }
                if (agree == 0) return Fail("game water query disagrees with the array (" + asked + " tested)");

                array = arr; data = d; count = n; orig = r; cur = (StormRules.WaterRect[])r.Clone(); origLevel = lv; ocean = oc;
                long baseAddr = Process.GetCurrentProcess().MainModule.BaseAddress.ToInt64();
                log("SEA ready: " + n + " water quads, " + sea + " at sea level, check " + agree + "/" + asked + ", pattern GTA5+0x" + (loc.ToInt64() - baseAddr).ToString("X"));
                return true;
            }
            catch (Exception ex) { return Fail(ex.GetType().Name + " " + ex.Message); }
        }

        private bool Fail(string why)
        {
            failed = true;
            log("SEA disabled: " + why + ". Surge stays waves + flooded engines.");
            return false;
        }

        // The game swaps its water array (e.g. Cayo Perico): forget everything, never write stale memory.
        private bool Unchanged()
        {
            if (Marshal.ReadIntPtr(array) == data && (ushort)Marshal.ReadInt16(array + 8) == count) return true;
            log("SEA array replaced by the game, released");
            data = IntPtr.Zero; applied = 0f; extended = false;
            return false;
        }

        // ------------------------------------------------------------------ flooding inland
        // Near the player, every sea rectangle edge that touches low land is pushed inland, so the
        // raised sea covers the beach, the canals and the streets behind them.
        private void ExtendNear(Vector3 me, int reach)
        {
            var next = (StormRules.WaterRect[])orig.Clone();
            int moved = 0;
            for (int i = 0; i < count; i++)
            {
                if (!ocean[i]) continue;
                StormRules.WaterRect q = next[i];
                float nx = Math.Max(q.MinX, Math.Min(q.MaxX, me.X)), ny = Math.Max(q.MinY, Math.Min(q.MaxY, me.Y));
                if ((nx - me.X) * (nx - me.X) + (ny - me.Y) * (ny - me.Y) > 600f * 600f) continue;
                for (int side = 0; side < 4; side++)
                {
                    if (!LandBeyond(q, side)) continue;
                    q = StormRules.Extend(q, side, reach, next, i);
                    next[i] = q;
                }
                if (q.MinX != orig[i].MinX || q.MinY != orig[i].MinY || q.MaxX != orig[i].MaxX || q.MaxY != orig[i].MaxY) moved++;
            }
            WriteBounds(next);
            extended = true; extendedAt = me;
            log("SEA spills inland: " + moved + " quads pushed up to " + reach + " m");
        }

        // Low ground (beach, street) just past this edge. Far ground is not loaded: answer no.
        private static bool LandBeyond(StormRules.WaterRect q, int side)
        {
            for (int k = 1; k <= 3; k++)
            {
                float t = k / 4f, x, y;
                if (side < 2) { x = side == 0 ? q.MaxX + 4f : q.MinX - 4f; y = q.MinY + (q.MaxY - q.MinY) * t; }
                else { y = side == 2 ? q.MaxY + 4f : q.MinY - 4f; x = q.MinX + (q.MaxX - q.MinX) * t; }
                OutputArgument z = new OutputArgument();
                if (Function.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, x, y, 800f, z, false, false))
                {
                    float g = z.GetResult<float>();
                    if (g > -1f && g < 40f) return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ raw writes
        private void WriteBounds(StormRules.WaterRect[] r)
        {
            for (int i = 0; i < count; i++)
            {
                StormRules.WaterRect a = r[i], b = cur[i];
                if (a.MinX == b.MinX && a.MinY == b.MinY && a.MaxX == b.MaxX && a.MaxY == b.MaxY) continue;
                IntPtr p = data + i * QuadSize;
                Marshal.WriteInt16(p, (short)a.MinX);
                Marshal.WriteInt16(p + 2, (short)a.MinY);
                Marshal.WriteInt16(p + 4, (short)a.MaxX);
                Marshal.WriteInt16(p + 6, (short)a.MaxY);
                cur[i] = a;
            }
            if (ReferenceEquals(r, orig)) extended = false;
        }

        private void WriteLevel(int i, float level)
        {
            Marshal.WriteInt32(data + i * QuadSize + LevelOffset, BitConverter.ToInt32(BitConverter.GetBytes(level), 0));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemInfo
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State, Protect, Type;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualQuery(IntPtr address, out MemInfo info, IntPtr length);

        // Committed, not a guard page, readable (and writable when asked) over the whole range.
        private static bool Mem(IntPtr p, int length, bool write)
        {
            if (p == IntPtr.Zero) return false;
            long end = p.ToInt64() + length;
            IntPtr q = p;
            while (q.ToInt64() < end)
            {
                MemInfo m;
                if (VirtualQuery(q, out m, (IntPtr)Marshal.SizeOf(typeof(MemInfo))) == IntPtr.Zero) return false;
                uint pr = m.Protect & 0xFF;
                bool ok = write ? pr == 0x04 || pr == 0x08 || pr == 0x40 || pr == 0x80 : pr == 0x02 || pr == 0x04 || pr == 0x08 || pr == 0x20 || pr == 0x40 || pr == 0x80;
                if (m.State != 0x1000 || !ok || (m.Protect & 0x100) != 0) return false;
                q = new IntPtr(m.BaseAddress.ToInt64() + m.RegionSize.ToInt64());
            }
            return true;
        }
    }
}
