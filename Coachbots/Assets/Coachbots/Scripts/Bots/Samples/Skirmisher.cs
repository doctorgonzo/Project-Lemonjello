using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Plants itself to get full radar range, shoots from standing, then makes short sideways runs
    /// to stay hard to hit. Leads its main-gun shots, uses the machine gun when closer, grabs energy
    /// it has seen when low, and repairs hulls and treads first.
    /// </summary>
    public sealed class Skirmisher : SampleBotBase
    {
        /// <summary>The range this bot normally fights at; coach range orders scale its other distances from it.</summary>
        protected override float MainRange => 450f;

        /// <summary>Patient: only shoots cover away once the enemy has stayed hidden behind it for this many seconds.</summary>
        protected override float BlastCoverAfter => 2f;

        private enum Mode { Plant, Run }

        private Mode _mode = Mode.Plant;
        private float _modeUntil;
        private int _orbit = 1;
        private int _hitsWhilePlanted;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) _orbit = -_orbit;
            if (_mode == Mode.Plant) _hitsWhilePlanted += s.HitsTaken.Count;

            ManageRepairs(s, c, 0.7f, 12f, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight,
                PartId.MainGun, PartId.Radar, PartId.MachineGun);

            bool fresh = HasTarget && SecondsSinceSeen(s) < 0.6f;

            // Plant (still: long radar, steady shots) until hit a few times or it's been a while; then run.
            if (_mode == Mode.Plant && (_hitsWhilePlanted >= 3 || (fresh && s.Time > _modeUntil)))
            {
                _mode = Mode.Run; _modeUntil = s.Time + 1.4f; _hitsWhilePlanted = 0;
            }
            else if (_mode == Mode.Run && s.Time > _modeUntil)
            {
                _mode = Mode.Plant; _modeUntil = s.Time + 3.5f;
            }

            Vec2 seen = PredictedTarget(s);
            bool clear = HasTarget && ClearLine(s.Position, seen);
            bool wantEnergy = WantPickup(s, 25f) && NearestPickup(s, out _);
            bool lost = !HasTarget || SecondsSinceSeen(s) > 4f;
            if (lost && !wantEnergy)
            {
                Search(s, c);
            }
            else if (wantEnergy && !fresh)
            {
                NearestPickup(s, out Vec2 pickup);
                Steer(s, c, GoTo(s, pickup));
                c.Throttle = 1f;
            }
            else if (HasTarget && !clear)
            {
                // Cover in the way: move to a spot with a clear shot.
                if (FindFiringSpot(s, seen, Range(450f), out Vec2 spot))
                {
                    Steer(s, c, GoTo(s, spot));
                    c.Throttle = 1f;
                }
                else Search(s, c);
            }
            else if (_mode == Mode.Run && HasTarget)
            {
                Vec2 target = PredictedTarget(s);
                float bearing = ArenaMath.AngleTo(s.Position, target);
                float dist = Vec2.Distance(s.Position, target);
                float bend = ArenaMath.Clamp((dist - Range(450f)) / 250f, -1f, 1f) * 40f;
                Steer(s, c, Navigate(s, bearing + Side(_orbit) * (90f - bend)));
                c.Throttle = 1f;
            }
            else
            {
                // Planted: stop, keep the nose roughly toward the threat.
                c.Throttle = 0f;
                if (HasTarget) Steer(s, c, ArenaMath.AngleTo(s.Position, PredictedTarget(s)));
                else c.Turn = 0f;
            }

            if (!HasTarget || SecondsSinceSeen(s) > 2.5f)
            {
                c.TurretTurn = 0f;
                return;
            }

            Vec2 aimTarget = PredictedTarget(s);
            float aimDist = Vec2.Distance(s.Position, aimTarget);
            ArenaMath.LeadAngle(s.Position, aimTarget, TargetVel, Info.MainGun.ProjectileSpeed, out float lead);
            float off = Aim(s, c, lead);

            bool open = ClearLine(s.Position, aimTarget);
            if (open && fresh && MathF.Abs(off) < 2.5f && s.MainGunReady && s.Energy > 8f) c.FireMainGun = true;
            if (open && fresh && aimDist < 450f && MathF.Abs(off) < 6f) c.FireMachineGun = true;
        }
    }
}
