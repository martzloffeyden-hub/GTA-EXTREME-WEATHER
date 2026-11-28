using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GTA;
using GTA.Math;

namespace ExtremeWeather
{
    // The map's own palms lean downwind. GTA's tree shader only sways them a little (its wind is
    // capped at 12 m/s), so the palm's world matrix itself is tipped about its foot and rocked by
    // the gusts. The original matrix is kept and written back as soon as the wind drops.
    internal sealed class Palms
    {
        private sealed class Tree { public Building B; public Prop P; public IntPtr Addr; public float[] M; public float Phase; }

        private static readonly string[] Names =
        {
            "prop_palm_fan_02_a", "prop_palm_fan_02_b", "prop_palm_fan_03_a", "prop_palm_fan_03_b", "prop_palm_fan_03_c",
            "prop_palm_fan_03_c_graff", "prop_palm_fan_03_d", "prop_palm_fan_03_d_graff", "prop_palm_fan_04_a", "prop_palm_fan_04_b",
            "prop_palm_fan_04_c", "prop_palm_fan_04_d", "prop_palm_huge_01a", "prop_palm_huge_01b", "prop_palm_med_01a",
            "prop_palm_med_01b", "prop_palm_med_01c", "prop_palm_med_01d", "prop_palm_sm_01a", "prop_palm_sm_01d",
            "prop_palm_sm_01e", "prop_palm_sm_01f", "prop_fan_palm_01a"
        };
        private const int MaxTrees = 80, MatrixOffset = 0x60;

        private readonly Action<string> log;
        private readonly Random rng = new Random();
        private readonly HashSet<int> hashes = new HashSet<int>();
        private Model[] models;
        private readonly Dictionary<long, Tree> trees = new Dictionary<long, Tree>();
        private readonly List<long> gone = new List<long>();
        private readonly float[] row = new float[3];
        private int nextScan;
        private bool reported;
        public float MaxLean = 45f;

        public Palms(Action<string> log) { this.log = log; }

        public void Update(Vector3 me, float windX, float windY, int now)
        {
            float wind = (float)Math.Sqrt(windX * windX + windY * windY);
            float lean = StormRules.PalmLean(wind, MaxLean);
            if (lean < .5f) { Restore(); return; }
            if (now >= nextScan) { nextScan = now + 3000; Scan(me); }

            double t = now / 1000.0;
            foreach (KeyValuePair<long, Tree> kv in trees)
            {
                Tree tr = kv.Value;
                if (!Alive(tr)) { gone.Add(kv.Key); continue; }
                // Palms rock around their mean lean; each tree has its own rhythm.
                float deg = lean * (1f + .18f * (float)Math.Sin(t * 2.6 + tr.Phase));
                for (int r = 0; r < 3; r++)
                {
                    float x = tr.M[r * 4], y = tr.M[r * 4 + 1], z = tr.M[r * 4 + 2];
                    StormRules.TipToward(windX, windY, deg, ref x, ref y, ref z);
                    row[0] = x; row[1] = y; row[2] = z;
                    Marshal.Copy(row, 0, tr.Addr + MatrixOffset + r * 16, 3);
                }
            }
            foreach (long k in gone) trees.Remove(k);
            gone.Clear();
        }

        public void Restore()
        {
            foreach (Tree tr in trees.Values) if (Alive(tr)) Marshal.Copy(tr.M, 0, tr.Addr + MatrixOffset, 12);
            trees.Clear();
        }

        // The building still exists and still lives at the same address (not streamed out and reused).
        private static bool Alive(Tree tr)
        {
            if (tr.B != null) return tr.B.Exists() && tr.B.MemoryAddress == tr.Addr;
            return tr.P != null && tr.P.Exists() && tr.P.MemoryAddress == tr.Addr;
        }

        private void Scan(Vector3 me)
        {
            // Let go of trees left behind (their matrix goes back first).
            foreach (KeyValuePair<long, Tree> kv in trees)
            {
                Tree tr = kv.Value;
                bool alive = Alive(tr);
                Vector3 p = !alive ? Vector3.Zero : tr.B != null ? tr.B.Position : tr.P.Position;
                if (alive && p.DistanceTo2D(me) < 190f) continue;
                if (alive) Marshal.Copy(tr.M, 0, tr.Addr + MatrixOffset, 12);
                gone.Add(kv.Key);
            }
            foreach (long k in gone) trees.Remove(k);
            gone.Clear();

            if (models == null)
            {
                models = new Model[Names.Length];
                for (int i = 0; i < Names.Length; i++) { models[i] = new Model(Names[i]); hashes.Add(models[i].Hash); }
            }
            int buildings = 0, props = 0;
            foreach (Building b in World.GetNearbyBuildings(me, 150f))
            {
                if (trees.Count >= MaxTrees) break;
                if (b == null || !hashes.Contains(b.Model.Hash)) continue;
                if (Track(b.MemoryAddress, b, null)) buildings++;
            }
            foreach (Prop p in World.GetNearbyProps(me, 150f, models))
            {
                if (trees.Count >= MaxTrees) break;
                if (p != null && p.Exists() && Track(p.MemoryAddress, null, p)) props++;
            }
            if (!reported && buildings + props > 0)
            {
                reported = true;
                log("PALMS bending: " + buildings + " map palms, " + props + " palm props near the player");
            }
        }

        private bool Track(IntPtr addr, Building b, Prop p)
        {
            if (addr == IntPtr.Zero || trees.ContainsKey(addr.ToInt64())) return false;
            float[] m = new float[12];
            Marshal.Copy(addr + MatrixOffset, m, 0, 12);
            // Only a standing tree with a clean rotation matrix (fallen palms and odd data are left alone).
            float ux = m[8], uy = m[9], uz = m[10];
            float len = (float)Math.Sqrt(ux * ux + uy * uy + uz * uz);
            if (Math.Abs(len - 1f) > .02f || uz < .9f) return false;
            Tree tr = new Tree();
            tr.B = b; tr.P = p; tr.Addr = addr; tr.M = m; tr.Phase = (float)(rng.NextDouble() * Math.PI * 2.0);
            trees.Add(addr.ToInt64(), tr);
            return true;
        }
    }
}
