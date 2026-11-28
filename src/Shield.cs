using GTA;
using GTA.Math;

namespace ExtremeWeather
{
    // With WindAffectsPlayer = false the storm hurts NPCs only: wind and tornado already skip the player,
    // and this keeps flying debris and flung cars from hitting him. Near a tornado or in debris-carrying
    // winds the player and his car are collision-proof; proofs are removed only if this mod set them.
    public sealed partial class HurricaneScript
    {
        private bool shielded;
        private Vehicle shieldCar;

        private bool StormNear(Ped me)
        {
            if (active && wind >= 18f) return true;   // StormRules.DebrisPerSecond starts at 18 m/s
            foreach (Tornado t in tornadoes)
            {
                float reach = t.Rc * 3f + 80f;
                if (t.Base.DistanceTo2D(me.Position) < reach) return true;
            }
            return false;
        }

        private void Shield(Ped me, bool near)
        {
            if (me == null || !me.Exists()) return;
            Vehicle car = me.CurrentVehicle;
            if (shieldCar != null && (!near || car == null || shieldCar.Handle != car.Handle)) { Proof(shieldCar, false); shieldCar = null; }
            if (near)
            {
                Proof(me, true);
                if (car != null) { Proof(car, true); shieldCar = car; }
                shielded = true;
            }
            else if (shielded) { Proof(me, false); shielded = false; }
        }

        private static void Proof(Entity e, bool on)
        {
            if (e == null || !e.Exists()) return;
            e.IsCollisionProof = on;
        }
    }
}
