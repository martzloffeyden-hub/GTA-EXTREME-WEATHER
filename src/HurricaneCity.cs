using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace ExtremeWeather
{
    // How the city lives the storm: coastal evacuation that jams the freeways, shopkeepers boarding up
    // their windows, empty streets in the eyewall, fallen palms and trash everywhere afterwards.
    public sealed partial class HurricaneScript
    {
        private sealed class Worker { public Ped P; public int Until; }

        private bool evacOn = true, boardsOn = true;
        private int maxBoards = 24, aftermathMinutes = 8, nextEvac, nextBoard;
        private readonly HashSet<int> evacuated = new HashSet<int>();
        private readonly List<Prop> boards = new List<Prop>();
        private readonly List<Prop> wreckage = new List<Prop>();
        private readonly List<Worker> workers = new List<Worker>();

        private void LoadCityConfig(ScriptSettings c)
        {
            evacOn = c.GetValue("City", "Evacuation", true);
            boardsOn = c.GetValue("City", "BoardUpWindows", true);
            maxBoards = Math.Max(0, Math.Min(60, c.GetValue("City", "MaxBoards", 24)));
            aftermathMinutes = Math.Max(1, Math.Min(60, c.GetValue("City", "AftermathMinutes", 8)));
        }

        // Densities only last one frame. From the warning on, the storm decides who is outside.
        private void Crowd(Ped me, int now)
        {
            if (suspended || stage < Stage.Warning) return;
            float cars, peds;
            switch (stage)
            {
                case Stage.Warning: cars = 1f; peds = .6f; break;
                case Stage.OuterBands: cars = .25f; peds = .15f; break;
                case Stage.Eyewall: case Stage.Eye: case Stage.BackEyewall: cars = .05f; peds = .03f; break;
                case Stage.Departing: cars = .2f; peds = .12f; break;
                default: cars = .35f; peds = .3f; break;
            }
            Function.Call(Hash.SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, cars);
            Function.Call(Hash.SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, cars);
            Function.Call(Hash.SET_PED_DENSITY_MULTIPLIER_THIS_FRAME, peds);
            Function.Call(Hash.SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME, peds, peds);
        }

        private void City(Ped me, int now)
        {
            if (suspended) return;
            for (int i = workers.Count - 1; i >= 0; i--)
            {
                Worker w = workers[i];
                if (w.P == null || !w.P.Exists() || w.P.IsDead || now >= w.Until)
                {
                    if (w.P != null && w.P.Exists()) { w.P.Task.ClearAll(); w.P.BlockPermanentEvents = false; w.P.IsPersistent = false; w.P.MarkAsNoLongerNeeded(); }
                    workers.RemoveAt(i);
                }
            }
            if (evacOn && (stage == Stage.Watch || stage == Stage.Warning) && now >= nextEvac) { nextEvac = now + 3000; Evacuate(me); }
            if (boardsOn && (stage == Stage.Watch || stage == Stage.Warning || stage == Stage.OuterBands) && now >= nextBoard) { nextBoard = now + 9000; BoardUp(me, now); }
        }

        // Away from the ocean: north-east of the city, south-east of Paleto Bay.
        private static Vector3 Inland(Vector3 p) { return p.Y > 5000f ? new Vector3(.7f, -.7f, 0f) : new Vector3(.6f, .8f, 0f); }

        private void Evacuate(Ped me)
        {
            int tasked = 0;
            foreach (Vehicle v in World.GetNearbyVehicles(me.Position, 220f))
            {
                if (tasked >= 4 || evacuated.Count > 120) break;
                if (v == null || !v.Exists() || v.IsDead || v.IsPersistent || evacuated.Contains(v.Handle) || v.ClassType == VehicleClass.Emergency) continue;
                Ped d = v.Driver;
                if (d == null || !d.Exists() || d.IsDead || d.IsPlayer || d.IsPersistent || !Coastal(v.Position)) continue;
                evacuated.Add(v.Handle);
                if (stage == Stage.Watch && rng.NextDouble() < .5) continue; // not everybody leaves at the first watch
                Vector3 target = v.Position + Inland(v.Position) * 2500f;
                float h;
                Vector3 road = World.GetNextPositionOnStreetWithHeading(target, out h, false);
                d.Task.DriveTo(v, road != Vector3.Zero ? road : target, 20f, VehicleDrivingFlags.DrivingModeStopForVehicles, 17f);
                d.KeepTaskWhenMarkedAsNoLongerNeeded = true;
                tasked++;
            }
            int fled = 0;
            foreach (Ped p in World.GetNearbyPeds(me, 120f))
            {
                if (fled >= 6) break;
                if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || !p.IsHuman || !p.IsOnFoot || p.IsPersistent || evacuated.Contains(p.Handle)) continue;
                if (!Coastal(p.Position)) continue;
                evacuated.Add(p.Handle);
                Vector3 sea = p.Position - Inland(p.Position) * 200f;
                Function.Call(Hash.TASK_SMART_FLEE_COORD, p, sea.X, sea.Y, sea.Z, 600f, -1, true, false);
                fled++;
            }
        }

        // A passer-by nails plywood over the nearest window.
        private void BoardUp(Ped me, int now)
        {
            if (boards.Count >= maxBoards || workers.Count >= 3) return;
            foreach (Ped p in World.GetNearbyPeds(me, 50f))
            {
                if (p == null || !p.Exists() || p.IsDead || p.IsPlayer || !p.IsHuman || !p.IsOnFoot || p.IsPersistent || (int)p.PedType == 6) continue;
                Vector3 hit, normal;
                if (!FindWall(p, out hit, out normal)) continue;
                Prop board = PlaceBoard(hit, normal);
                if (board == null) return;
                boards.Add(board);
                p.IsPersistent = true;
                p.BlockPermanentEvents = true;
                Vector3 stand = hit + normal * 1f;
                TaskSequence seq = new TaskSequence();
                seq.AddTask.FollowNavMeshTo(stand, PedMoveBlendRatio.Walk, 12000, .5f, (FollowNavMeshFlags)0, 40000f);
                seq.AddTask.TurnTo(board, 1500);
                seq.AddTask.StartScenarioInPlace("WORLD_HUMAN_HAMMERING", 0, true);
                seq.Close();
                p.Task.PerformSequence(seq);
                seq.Dispose();
                Worker w = new Worker();
                w.P = p; w.Until = now + 40000;
                workers.Add(w);
                return;
            }
        }

        private bool FindWall(Ped p, out Vector3 hit, out Vector3 normal)
        {
            hit = Vector3.Zero; normal = Vector3.Zero;
            Vector3 origin = p.Position + new Vector3(0f, 0f, .4f);
            Vector3[] dirs = { p.ForwardVector, p.RightVector, -p.ForwardVector, -p.RightVector };
            float best = 99f;
            foreach (Vector3 d in dirs)
            {
                RaycastResult r = World.Raycast(origin, origin + d * 7f, IntersectFlags.Map, p);
                if (!r.DidHit || Math.Abs(r.SurfaceNormal.Z) > .3f) continue;
                float dist = r.HitPosition.DistanceTo(origin);
                if (dist < .8f || dist >= best) continue;
                bool taken = false;
                foreach (Prop b in boards) if (b != null && b.Exists() && b.Position.DistanceTo(r.HitPosition) < 2.2f) taken = true;
                if (taken) continue;
                best = dist; hit = r.HitPosition; normal = r.SurfaceNormal;
            }
            return best < 99f;
        }

        // Turn the board so its thin side faces out of the wall, centred at window height.
        private Prop PlaceBoard(Vector3 hit, Vector3 normal)
        {
            Model m = new Model("prop_cons_plyboard_01");
            if (!m.IsInCdImage) m = new Model("prop_cons_ply01");
            if (!m.IsInCdImage || !m.Request(500)) return null;
            float gz;
            if (!World.GetGroundHeight(hit + new Vector3(0f, 0f, 2f), out gz, GetGroundHeightMode.Normal)) gz = hit.Z - .4f;
            Vector3 pos = new Vector3(hit.X, hit.Y, gz + 1.4f) + normal * .06f;
            Vector3 min, max;
            m.GetDimensions(out min, out max);
            Vector3 size = max - min;
            float yawY = (float)(Math.Atan2(-normal.X, normal.Y) * 180.0 / Math.PI);
            Vector3 rot;
            if (size.Z <= size.X && size.Z <= size.Y) rot = new Vector3(90f, 0f, yawY);      // lying flat: stand it up
            else if (size.Y <= size.X) rot = new Vector3(0f, 0f, yawY);                     // thin along Y
            else rot = new Vector3(0f, 0f, yawY + 90f);                                      // thin along X
            Prop board = Prop.Create(m, pos, rot, false, false);
            m.MarkAsNoLongerNeeded();
            if (board == null) return null;
            board.IsPositionFrozen = true;
            board.IsPersistent = true;
            return board;
        }

        // =================================================================== aftermath
        private void Aftermath(Ped me)
        {
            int cat = StormRules.Category(vmax0);
            int palms = Math.Max(0, Math.Min(6, cat + 1)), piles = 6 + 2 * Math.Max(0, cat);
            for (int i = 0; i < palms + piles; i++)
            {
                bool palm = i < palms;
                double a = rng.NextDouble() * Math.PI * 2.0;
                float d = 60f + 140f * (float)rng.NextDouble();
                Vector3 c = me.Position + new Vector3((float)Math.Cos(a) * d, (float)Math.Sin(a) * d, 0f);
                float h;
                Vector3 p = World.GetNextPositionOnStreetWithHeading(c, out h, true);
                if (p == Vector3.Zero || Function.Call<bool>(Hash.IS_SPHERE_VISIBLE, p.X, p.Y, p.Z, 4f)) continue;
                Model m = new Model(palm ? "prop_palm_med_01b" : StreetDebris[rng.Next(StreetDebris.Length)]);
                if (!m.IsInCdImage || !m.Request(500)) continue;
                Vector3 rot = palm ? new Vector3(86f, 0f, h + 70f + (float)rng.NextDouble() * 40f) : new Vector3(0f, 0f, (float)rng.NextDouble() * 360f);
                Prop prop = Prop.Create(m, p + new Vector3(0f, 0f, palm ? .6f : .2f), rot, false, !palm);
                m.MarkAsNoLongerNeeded();
                if (prop == null) continue;
                prop.IsPositionFrozen = palm;
                prop.IsPersistent = true;
                wreckage.Add(prop);
            }
            int hurt = (cat + 1) * (40 + rng.Next(60)), homes = (cat + 1) * 180000;
            Alert("~b~Interim report on " + name + "~s~ : " + hurt + " injured, roads blocked by trees, " +
                homes.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + " homes affected. Beware of downed power lines.");
        }

        private void CleanCity(bool hard)
        {
            foreach (Worker w in workers) if (w.P != null && w.P.Exists()) { w.P.Task.ClearAll(); w.P.BlockPermanentEvents = false; w.P.IsPersistent = false; w.P.MarkAsNoLongerNeeded(); }
            workers.Clear();
            foreach (Prop p in boards) DropProp(p);
            foreach (Prop p in wreckage) DropProp(p);
            boards.Clear();
            wreckage.Clear();
            evacuated.Clear();
        }
    }
}
