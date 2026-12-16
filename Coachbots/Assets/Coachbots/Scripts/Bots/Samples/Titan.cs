using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Titan chassis: two main guns on one turret, no machine gun, and main-gun shots cost extra energy.
    /// Plants at medium range for steady aim and long radar, then shifts sideways when hit. Rations its
    /// energy: alternates barrels for a steady stream when it has plenty, slows to one barrel when low,
    /// and only fires both at once when a hit is near certain. Collects energy it has seen when running dry.
    /// </summary>
    public sealed class Titan : SampleBotBase, IChassisChoice
    {
        /// <summary>The range this bot normally fights at; coach range orders scale its other distances from it.</summary>
        protected override float MainRange => 520f;

        /// <summary>
        /// Eager: shoots away cover that has blocked its shot at an enemy on radar for this many seconds. With no
        /// machine gun, that means main-gun shots, so only with plenty of energy (BlastCoverMainGunEnergy).
        /// </summary>
        protected override float BlastCoverAfter => 1f;

        public ChassisType Chassis => ChassisType.Titan;

        private const float PreferredRange = 520f;

        private enum Mode { Plant, Shift }

        private Mode _mode = Mode.Plant;
        private float _modeUntil;
        private int _side = 1;
        private int _hitsWhilePlanted;
        private float _lastShot = -99f;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) _side = -_side;
            if (_mode == Mode.Plant) foreach (HitReport h in s.HitsTaken) if (h.Weapon == WeaponType.MainGun) _hitsWhilePlanted++;

            float shotCost = Info.MainGun.EnergyCost;
            // Energy is ammunition: only repair with plenty to spare.
            ManageRepairs(s, c, 0.5f, shotCost * 12f, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight,
                PartId.MainGun, PartId.SecondMainGun, PartId.Radar);

            bool fresh = HasTarget && SecondsSinceSeen(s) < 0.6f;
            if (_mode == Mode.Plant && (_hitsWhilePlanted >= 2 || (fresh && s.Time > _modeUntil)))
            {
                _mode = Mode.Shift; _modeUntil = s.Time + 1.2f; _hitsWhilePlanted = 0; _side = -_side;
            }
            else if (_mode == Mode.Shift && s.Time > _modeUntil)
            {
                _mode = Mode.Plant; _modeUntil = s.Time + 4f;
            }

            Vec2 seen = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, seen);
            bool lost = !HasTarget || SecondsSinceSeen(s) > 4f;
            bool needEnergy = WantPickup(s, shotCost * 5f) && NearestPickup(s, out _);

            if (needEnergy && (!fresh || dist > 250f || s.Energy < shotCost))
            {
                NearestPickup(s, out Vec2 pickup);
                Steer(s, c, GoTo(s, pickup));
                c.Throttle = 1f;
            }
            else if (lost)
            {
                Search(s, c);
            }
            else if (!ClearLine(s.Position, seen))
            {
                if (FindFiringSpot(s, seen, Range(PreferredRange), out Vec2 spot))
                {
                    Steer(s, c, GoTo(s, spot));
                    c.Throttle = 1f;
                }
                else Search(s, c);
            }
            else if (dist < 220f || _mode == Mode.Shift)
            {
                // Too close (no machine gun to brawl with) or just got hit: slide sideways, opening the range.
                float bearing = ArenaMath.AngleTo(s.Position, seen);
                float bend = ArenaMath.Clamp((dist - Range(PreferredRange)) / 200f, -1f, 1f) * 45f;
                Steer(s, c, Navigate(s, bearing + Side(_side) * (90f - bend)));
                c.Throttle = 1f;
            }
            else if (dist > Range(PreferredRange) + 250f)
            {
                Steer(s, c, GoTo(s, seen));
                c.Throttle = 1f;
            }
            else
            {
                // Planted: still, nose (front armor) toward the enemy.
                c.Throttle = 0f;
                Steer(s, c, ArenaMath.AngleTo(s.Position, seen));
            }

            if (!HasTarget || SecondsSinceSeen(s) > 2.5f) { c.TurretTurn = 0f; return; }

            ArenaMath.LeadAngle(s.Position, seen, TargetVel, Info.MainGun.ProjectileSpeed, out float lead);
            float off = Aim(s, c, lead);
            if (!fresh || !ClearLine(s.Position, seen)) return;

            // How sure is this shot? Close, slow or square-on targets are easy.
            float tolerance = dist < 300f ? 4f : 2.5f;
            if (MathF.Abs(off) > tolerance) return;
            bool sure = dist < 300f || TargetVel.Length < 25f;

            float energy = s.Energy;
            float gap = s.Time - _lastShot;
            if (sure && energy > shotCost * 2f + 4f && s.MainGunReady && s.SecondMainGunReady)
            {
                c.FireMainGun = true; c.FireSecondMainGun = true; _lastShot = s.Time;
            }
            else if (energy > shotCost * 6f || (energy > shotCost * 2f && gap > Info.MainGun.FireInterval))
            {
                // Plenty of energy: alternate barrels. Running low: one shot per reload at most.
                if (s.MainGunReady) { c.FireMainGun = true; _lastShot = s.Time; }
                else if (s.SecondMainGunReady) { c.FireSecondMainGun = true; _lastShot = s.Time; }
            }
            else if (sure && energy >= shotCost && gap > Info.MainGun.FireInterval)
            {
                if (s.MainGunReady) { c.FireMainGun = true; _lastShot = s.Time; }
                else if (s.SecondMainGunReady) { c.FireSecondMainGun = true; _lastShot = s.Time; }
            }
        }
    }
}
