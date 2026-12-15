using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Dart chassis: machine gun only, fast, thin armor. Never stops in a fight: circles the enemy at
    /// close range, jinking in and out so main-gun shots aimed at it miss, and grinds down the enemy's
    /// treads and sides with the machine gun. Repairs treads first, because speed is its armor.
    /// </summary>
    public sealed class Dart : SampleBotBase, IChassisChoice
    {
        public ChassisType Chassis => ChassisType.Dart;

        private const float OrbitRadius = 190f;

        private int _orbit = 1;
        private float _jink;
        private float _jinkUntil;
        private float _flipAt = 6f;
        private uint _seed = 0x9E3779B9u;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) _orbit = -_orbit;

            ManageRepairs(s, c, 0.6f, 6f, PartId.TreadLeft, PartId.TreadRight, PartId.RearHull, PartId.FrontHull,
                PartId.MachineGun, PartId.Radar);

            bool lost = !HasTarget || SecondsSinceSeen(s) > 3f;
            if (lost)
            {
                bool hurt = s.GetPart(PartId.TreadLeft).Fraction < 0.7f || s.GetPart(PartId.TreadRight).Fraction < 0.7f;
                if ((hurt || s.Energy < 30f) && NearestPickup(s, out Vec2 pickup))
                {
                    Steer(s, c, Navigate(s, ArenaMath.AngleTo(s.Position, pickup)));
                    c.Throttle = 1f;
                }
                else Search(s, c);
                c.TurretTurn = 0f;
                return;
            }

            Vec2 target = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, target);
            float bearing = ArenaMath.AngleTo(s.Position, target);

            // Jink: every fraction of a second, bend the orbit in or out by a random amount, so a gunner
            // leading our current velocity misses. Every few seconds, reverse the orbit.
            if (s.Time > _jinkUntil)
            {
                _jink = Rand(-35f, 35f);
                _jinkUntil = s.Time + Rand(0.35f, 0.8f);
            }
            if (s.Time > _flipAt)
            {
                _orbit = -_orbit;
                _flipAt = s.Time + Rand(4f, 8f);
            }
            foreach (HitReport h in s.HitsTaken)
                if (h.Weapon == WeaponType.MainGun && h.Damage > 0f) { _jinkUntil = 0f; }

            if (!ClearLine(s.Position, target) && FindFiringSpot(s, target, OrbitRadius, out Vec2 spot))
            {
                Steer(s, c, Navigate(s, ArenaMath.AngleTo(s.Position, spot)));
            }
            else
            {
                // Circle at OrbitRadius: steer inward when far, outward when close.
                float bend = ArenaMath.Clamp((dist - OrbitRadius) / 100f, -1f, 1f) * 55f;
                Steer(s, c, Navigate(s, bearing + _orbit * (90f - bend) + _jink));
            }
            c.Throttle = 1f;

            if (SecondsSinceSeen(s) > 2f) { c.TurretTurn = 0f; return; }

            ArenaMath.LeadAngle(s.Position, target, TargetVel, Info.MachineGun.ProjectileSpeed, out float lead);
            float off = Aim(s, c, lead);
            bool fresh = SecondsSinceSeen(s) < 0.4f;
            if (fresh && dist < 480f && MathF.Abs(off) < 7f && ClearLine(s.Position, target)) c.FireMachineGun = true;
        }

        /// <summary>A tiny seeded generator, so matches stay deterministic.</summary>
        private float Rand(float min, float max)
        {
            _seed ^= _seed << 13; _seed ^= _seed >> 17; _seed ^= _seed << 5;
            return min + (max - min) * ((_seed & 0xFFFFFF) / 16777216f);
        }
    }
}
