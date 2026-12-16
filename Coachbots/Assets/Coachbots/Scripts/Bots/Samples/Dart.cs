using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Dart chassis: machine gun only, fast, thin armor, armor-stripping rounds. Never stops in a fight:
    /// circles the enemy at long machine-gun range, jinking in and out and reversing now and then so shots
    /// aimed at it miss, while its machine gun strips armor and then chews through. Never repairs
    /// mid-fight (half speed, no firing); out of the fight it repairs treads first, because speed is its armor.
    /// </summary>
    public sealed class Dart : SampleBotBase, IChassisChoice
    {
        /// <summary>The range this bot normally fights at; coach range orders scale its other distances from it.</summary>
        protected override float MainRange => 500f;

        /// <summary>Patient: only shoots cover away once the enemy has stayed hidden behind it for this many seconds.</summary>
        protected override float BlastCoverAfter => 2f;

        public ChassisType Chassis => ChassisType.Dart;

        private const float OrbitRadius = 500f;

        private int _orbit = 1;
        private float _jink;
        private float _jinkUntil;
        private float _flipAt = 6f;
        private uint _seed = 0x9E3779B9u;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) _orbit = -_orbit;

            // Repairing means half speed and no shooting: deadly for a Dart, so only repair out of the fight.
            if (HasTarget && SecondsSinceSeen(s) < 3f) c.Repair = null;
            else ManageRepairs(s, c, 0.7f, 4f, PartId.TreadLeft, PartId.TreadRight, PartId.RearHull, PartId.FrontHull,
                PartId.MachineGun, PartId.Radar);

            bool lost = !HasTarget || SecondsSinceSeen(s) > 3f;
            if (lost)
            {
                bool hurt = s.GetPart(PartId.TreadLeft).Fraction < 0.7f || s.GetPart(PartId.TreadRight).Fraction < 0.7f;
                if (WantPickup(s, hurt ? 999f : 30f) && NearestPickup(s, out Vec2 pickup))
                {
                    Steer(s, c, GoTo(s, pickup));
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

            if (!ClearLine(s.Position, target) && FindFiringSpot(s, target, Range(OrbitRadius), out Vec2 spot))
            {
                Steer(s, c, GoTo(s, spot));
            }
            else
            {
                // Circle at OrbitRadius: steer inward when far, outward when close.
                float bend = ArenaMath.Clamp((dist - Range(OrbitRadius)) / 100f, -1f, 1f) * (dist > Range(OrbitRadius) ? 80f : 45f);
                Steer(s, c, Navigate(s, bearing + Side(_orbit) * (90f - bend) + _jink));
            }
            c.Throttle = 1f;

            if (SecondsSinceSeen(s) > 2f) { c.TurretTurn = 0f; return; }

            ArenaMath.LeadAngle(s.Position, target, TargetVel, Info.MachineGun.ProjectileSpeed, out float lead);
            float off = Aim(s, c, lead);
            bool fresh = SecondsSinceSeen(s) < 0.6f;
            if (fresh && dist < 650f && MathF.Abs(off) < 9f && ClearLine(s.Position, target)) c.FireMachineGun = true;
        }

        /// <summary>A tiny seeded generator, so matches stay deterministic.</summary>
        private float Rand(float min, float max)
        {
            _seed ^= _seed << 13; _seed ^= _seed >> 17; _seed ^= _seed << 5;
            return min + (max - min) * ((_seed & 0xFFFFFF) / 16777216f);
        }
    }
}
