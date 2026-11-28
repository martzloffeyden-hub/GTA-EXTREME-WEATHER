using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace ExtremeWeather
{
    // What the wind does to things: debris torn loose and flying with the gusts, street furniture
    // sliding, vans and bikes pushed sideways, people knocked down in the open, the player fighting
    // a headwind, and the storm surge drowning engines on the low coast.
    public sealed partial class HurricaneScript
    {
        private sealed class Debris
        {
            public Prop P;
            public int Born;
            public float Tau, Seed;
        }

        private static readonly string[] StreetDebris =
        {
            "prop_cs_cardbox_01", "prop_cardbordbox_02a", "prop_cardbordbox_04a", "prop_cs_rub_binbag_01", "prop_ld_binbag_01",
            "p_binbag_01_s", "prop_cs_street_binbag_01", "prop_cs_bin_01", "prop_roadcone02a", "p_clothtarp_s"
        };
        private static readonly string[] BeachDebris = { "prop_beach_parasol_03", "prop_beach_parasol_05", "prop_beach_lg_float", "prop_beach_lg_surf" };
        private static readonly string[] LooseModels = { "prop_bin_05a", "prop_bin_01a", "prop_bin_07a", "prop_roadcone02a", "prop_cs_bin_01", "prop_cs_rub_binbag_01", "prop_ld_binbag_01" };
        private static readonly string[] CoastalZones = { "BEACH", "VCANA", "DELBE", "DELPE", "VESP", "ELYSIAN", "TERMINA", "AIRP", "PBLUFF", "BANHAMC", "CHU", "PROCOB", "PALETO", "PALCOV", "LOSPUER", "OCEANA" };

        private readonly List<Debris> debris = new List<Debris>();
        private Model[] looseModels;
        private int maxDebris = 18, nextForces, nextShelter, nextWater;
        private float debrisAcc;
        private bool playerSheltered, floodOn = true, rateOverridden, realFlood = true, bendPalms = true;
        private int floodReach = 400;
        private float seaRise;
        private readonly SeaLevel sea = new SeaLevel(Log);
        private readonly Palms palms = new Palms(Log);

        private void LoadForcesConfig(ScriptSettings c)
        {
            maxDebris = Math.Max(0, Math.Min(40, c.GetValue("Wind", "MaxDebris", 18)));
            floodOn = c.GetValue("Coast", "StormSurge", true);
            realFlood = c.GetValue("Coast", "RealFlood", true);
            floodReach = Math.Max(0, Math.Min(1500, c.GetValue("Coast", "FloodReachMeters", 400)));
            bendPalms = c.GetValue("Wind", "BendPalms", true);
            palms.MaxLean = StormRules.Clamp(c.GetValue("Wind", "MaxPalmLean", 45f), 0f, 60f);
        }

        private Vector3 WindDir()
        {
            return wind > .1f ? new Vector3(windX / wind, windY / wind, 0f) : Vector3.Zero;
        }

        private static bool Coastal(Vector3 p)
        {
            string z = Function.Call<string>(Hash.GET_NAME_OF_ZONE, p.X, p.Y, p.Z);
            return Array.IndexOf(CoastalZones, z) >= 0;
        }

        // A wall or building upwind breaks the wind.
        private static bool Sheltered(Entity e, Vector3 windDir)
        {
            if (Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, e) != 0) return true;
            Vector3 chest = e.Position + new Vector3(0f, 0f, .4f);
            RaycastResult hit = World.Raycast(chest, chest - windDir * 7f, IntersectFlags.Map, e);
            return hit.DidHit;
        }

        // Every frame: walking into the wind is slow.
        private void FrameForces(Ped me, int now)
        {
            if (suspended || !playerAffected) return;
            bool slow = false;
            if (wind > 20f && me.IsOnFoot && !playerSheltered)
            {
                Vector3 v = me.Velocity;
                float sp = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y);
                if (sp > .5f)
                {
                    Vector3 wd = WindDir();
                    float head = -(v.X * wd.X + v.Y * wd.Y) / sp;
                    float rate = StormRules.WalkRate(wind, head) * (Wading(me) ? .75f : 1f);
                    if (rate < 1f) { Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, me, rate); slow = true; }
                }
            }
            if (!slow && rateOverridden) Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, me, 1f);
            rateOverridden = slow;
        }

        private void Forces(Ped me, int now, float dt)
        {
            if (suspended) return;
            Vector3 wd = WindDir();
            if (now >= nextShelter) { nextShelter = now + 400; playerSheltered = wind < 15f || Sheltered(me, wd); }
            UpdateDebris(me, now, dt);
            if (wind < 15f) return;

            // ---- the player
            if (playerAffected && me.IsOnFoot && !playerSheltered && !me.IsRagdoll && rng.NextDouble() < StormRules.KnockdownChance(wind, dt))
            {
                Function.Call(Hash.SET_PED_TO_RAGDOLL, me, 1200, 2600, 0, false, false, false);
                me.Velocity += wd * Math.Min(8f, (wind - 25f) * .2f);
            }

            // ---- vehicles: side push, worst for vans, trucks and bikes
            Vehicle mine = me.CurrentVehicle;
            int n = 0;
            foreach (Vehicle v in World.GetNearbyVehicles(me.Position, 90f))
            {
                if (n >= 25) break;
                if (v == null || !v.Exists() || v.IsDead) continue;
                if (mine != null && v.Handle == mine.Handle && !playerAffected) continue;
                if (Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, v) != 0) continue;
                n++;
                float mass = 1500f;
                try { HandlingData h = v.HandlingData; if (h != null && h.IsValid && h.Mass > 50f) mass = h.Mass; } catch { }
                float a = StormRules.VehicleSideAccel(wind, Area(v.ClassType), mass);
                if (a <= 0f) continue;
                v.Velocity += wd * (a * dt);
                if ((v.ClassType == VehicleClass.Motorcycles || v.ClassType == VehicleClass.Cycles) && wind > 32f && rng.NextDouble() < .05)
                {
                    Ped rider = v.Driver;
                    if (rider != null && rider.Exists() && (playerAffected || !rider.IsPlayer)) Function.Call(Hash.KNOCK_PED_OFF_VEHICLE, rider);
                }
            }

            // ---- people in the open
            int k = 0;
            float chance = StormRules.KnockdownChance(wind, dt);
            if (chance > 0f)
            {
                foreach (Ped p in World.GetNearbyPeds(me, 60f))
                {
                    if (k >= 15) break;
                    if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || !p.IsHuman || !p.IsOnFoot) continue;
                    k++;
                    if (p.IsRagdoll) { p.Velocity += wd * Math.Min(6f, (wind - 25f) * .15f) * dt * 4f; continue; }
                    if (rng.NextDouble() < chance && Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, p) == 0)
                    {
                        Function.Call(Hash.SET_PED_TO_RAGDOLL, p, 1500, 3500, 0, false, false, false);
                        p.Velocity += wd * Math.Min(8f, (wind - 25f) * .2f);
                    }
                }
            }

            // ---- street furniture
            if (wind > 28f)
            {
                if (looseModels == null) looseModels = Loaded(LooseModels);
                int m = 0;
                foreach (Prop p in World.GetNearbyProps(me.Position, 35f, looseModels))
                {
                    if (m >= 10) break;
                    if (p == null || !p.Exists()) continue;
                    m++;
                    Function.Call(Hash.ACTIVATE_PHYSICS, p);
                    Vector3 v = p.Velocity;
                    p.Velocity = new Vector3(StormRules.Relax(v.X, windX * .6f, dt, 2.5f), StormRules.Relax(v.Y, windY * .6f, dt, 2.5f), v.Z);
                }
            }

            SpawnDebris(me, now, dt);
            if (floodOn) Surge(me, now);
        }

        private static float Area(VehicleClass c)
        {
            switch (c)
            {
                case VehicleClass.Motorcycles: case VehicleClass.Cycles: return 1.2f;
                case VehicleClass.Super: case VehicleClass.Sports: return 3.9f;
                case VehicleClass.SUVs: case VehicleClass.OffRoad: return 7f;
                case VehicleClass.Vans: return 9f;
                case VehicleClass.Utility: return 10f;
                case VehicleClass.Industrial: return 14f;
                case VehicleClass.Commercial: return 18f;
                case VehicleClass.Service: return 20f;
                default: return 5f;
            }
        }

        private static Model[] Loaded(string[] names)
        {
            List<Model> ok = new List<Model>();
            foreach (string n in names) { Model m = new Model(n); if (m.IsInCdImage) ok.Add(m); }
            return ok.ToArray();
        }

        // =================================================================== flying debris
        private void SpawnDebris(Ped me, int now, float dt)
        {
            debrisAcc += StormRules.DebrisPerSecond(wind) * dt;
            if (debrisAcc < 1f) return;
            debrisAcc -= 1f;
            if (debris.Count >= maxDebris) return;
            Vector3 wd = WindDir();
            Vector3 side = new Vector3(-wd.Y, wd.X, 0f);
            Vector3 pos = me.Position - wd * (35f + 25f * (float)rng.NextDouble()) + side * (((float)rng.NextDouble() - .5f) * 40f);
            float gz;
            if (!World.GetGroundHeight(pos + new Vector3(0f, 0f, 40f), out gz, GetGroundHeightMode.Normal)) return;
            pos.Z = gz + .6f;
            bool beach = Coastal(pos) && rng.NextDouble() < .35;
            string[] set = beach ? BeachDebris : StreetDebris;
            Model m = new Model(set[rng.Next(set.Length)]);
            if (!m.IsInCdImage || !m.Request(300)) return;
            Prop p = Prop.Create(m, pos, true, false);
            m.MarkAsNoLongerNeeded();
            if (p == null) return;
            Function.Call(Hash.ACTIVATE_PHYSICS, p);
            p.Velocity = new Vector3(windX * .6f, windY * .6f, 2f);
            Debris d = new Debris();
            d.P = p; d.Born = now; d.Seed = (float)rng.NextDouble() * 6f;
            d.Tau = set == BeachDebris ? .4f : (m.Hash == new Model("prop_cs_bin_01").Hash ? 1.4f : .6f);
            debris.Add(d);
        }

        private void UpdateDebris(Ped me, int now, float dt)
        {
            for (int i = debris.Count - 1; i >= 0; i--)
            {
                Debris d = debris[i];
                Prop p = d.P;
                if (p == null || !p.Exists() || now - d.Born > 20000 || p.Position.DistanceTo(me.Position) > 140f)
                {
                    DropProp(p);
                    debris.RemoveAt(i);
                    continue;
                }
                float t = (now - d.Born) / 1000f;
                float lift = .12f * wind * (float)Math.Sin(t * 3f + d.Seed); // tumbling: caught by updrafts, dropped again
                Vector3 v = p.Velocity;
                p.Velocity = new Vector3(StormRules.Relax(v.X, windX, dt, d.Tau), StormRules.Relax(v.Y, windY, dt, d.Tau), StormRules.Relax(v.Z, lift, dt, d.Tau * 2f));
            }
        }

        private static void DropProp(Prop p)
        {
            if (p == null || !p.Exists()) return;
            if (!p.IsOnScreen) p.Delete();
            else { p.IsPersistent = false; p.MarkAsNoLongerNeeded(); }
        }

        // =================================================================== storm surge
        // The sea itself rises (SeaLevel, called every 200 ms) and spills inland, with huge waves
        // running up the beach and engines drowning on the low coast.
        private void Surge(Ped me, int now)
        {
            if (realFlood)
            {
                seaRise = StormRules.Approach(seaRise, surge, .04f * .2f);
                sea.Apply(seaRise, me.Position, floodReach);
            }
            if (surge < .8f || now < nextWater || !Coastal(me.Position)) return;
            nextWater = now + 1500;
            for (int k = 0; k < 8; k++)
            {
                double a = rng.NextDouble() * Math.PI * 2.0;
                float d = 40f + 220f * (float)rng.NextDouble();
                float x = me.Position.X + (float)Math.Cos(a) * d, y = me.Position.Y + (float)Math.Sin(a) * d;
                OutputArgument h = new OutputArgument();
                if (Function.Call<bool>(Hash.GET_WATER_HEIGHT_NO_WAVES, x, y, me.Position.Z + 30f, h))
                    Function.Call(Hash.MODIFY_WATER, x, y, 30f, surge * .8f);
            }
            // Engines that suck water in the low streets of the coast.
            foreach (Vehicle v in World.GetNearbyVehicles(me.Position, 80f))
            {
                if (v == null || !v.Exists() || !v.IsEngineRunning || v.Speed < 2f) continue;
                if (!playerAffected && me.CurrentVehicle != null && me.CurrentVehicle.Handle == v.Handle) continue; // NPCs only
                if (v.Position.Z > surge + 2.5f || !Coastal(v.Position) || rng.NextDouble() > .15) continue;
                v.EngineHealth = Math.Max(150f, v.EngineHealth - 120f);
                if (v.EngineHealth < 300f)
                {
                    v.IsEngineRunning = false;
                    if (me.CurrentVehicle != null && me.CurrentVehicle.Handle == v.Handle)
                        Notification.PostTicker("~r~Engine drowned~s~: surge water got into the intake.", false, false);
                }
            }
        }

        private bool Wading(Ped me)
        {
            return floodOn && surge > .8f && me.Position.Z < surge + 2.5f && Coastal(me.Position);
        }

        private void ClearForces()
        {
            foreach (Debris d in debris) DropProp(d.P);
            debris.Clear();
            Ped me = Game.Player.Character;
            if (rateOverridden && me != null && me.Exists()) Function.Call(Hash.SET_PED_MOVE_RATE_OVERRIDE, me, 1f);
            rateOverridden = false;
        }
    }
}
