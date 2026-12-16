using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Sniper chassis: long radar, slightly thinner armor. A cautious marksman: picks a nest at long range,
    /// close to cover, plants there (still = longest radar, steadiest aim) and fires the main gun only from
    /// safety. When a heavy shot lands, or the enemy gets close, it runs: behind cover if there is any, else
    /// to a far nest. Repairs while hidden. The machine gun is only for self-defense up close.
    /// </summary>
    public sealed class Sniper : SampleBotBase, IChassisChoice
    {
        /// <summary>The range this bot normally fights at; coach range orders scale its other distances from it.</summary>
        protected override float MainRange => 820f;

        /// <summary>Never shoots cover away on purpose (negative = never): it moves to a nest with a clear shot instead.</summary>
        protected override float BlastCoverAfter => -1f;

        public ChassisType Chassis => ChassisType.Sniper;

        private const float NestRange = 820f;
        private const float TooClose = 480f;

        private enum Mode { Nest, Hide }

        private Mode _mode = Mode.Nest;
        private float _hideUntil;
        private Vec2 _goal;
        private bool _hasGoal;
        private float _replanAt;
        private int _dodge = 1;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) { _dodge = -_dodge; _replanAt = 0f; }

            foreach (HitReport h in s.HitsTaken)
            {
                if (h.Weapon == WeaponType.MainGun && h.Damage > 0f && _mode != Mode.Hide && s.Orders.Cover != CoverUse.FightInOpen)
                {
                    _mode = Mode.Hide; _hideUntil = s.Time + 2.5f; _replanAt = 0f;
                }
            }

            bool hiding = _mode == Mode.Hide;
            ManageRepairs(s, c, hiding ? 0.85f : 0.5f, 6f, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight,
                PartId.Radar, PartId.MainGun, PartId.MachineGun);

            bool lost = !HasTarget || SecondsSinceSeen(s) > 5f;
            if (lost)
            {
                _mode = Mode.Nest;
                if (WantPickup(s, 20f) && NearestPickup(s, out Vec2 pickup))
                {
                    Steer(s, c, GoTo(s, pickup));
                    c.Throttle = 1f;
                }
                else Search(s, c);
                c.TurretTurn = 0f;
                return;
            }

            Vec2 enemy = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, enemy);

            // Stay hidden until the timer runs out and any repair has finished.
            if (hiding && s.Time > _hideUntil && s.Repairing == null) { _mode = Mode.Nest; _replanAt = 0f; }
            if (!hiding && dist < Range(TooClose) && (!_hasGoal || Vec2.Distance(_goal, enemy) < Range(TooClose))) _replanAt = 0f;

            if (s.Time >= _replanAt)
            {
                _hasGoal = _mode == Mode.Hide ? FindHide(s, enemy, out _goal) : FindNest(s, enemy, out _goal);
                if (!_hasGoal && _mode == Mode.Hide) _hasGoal = FindNest(s, enemy, out _goal);
                _replanAt = s.Time + 0.6f;
            }

            bool atGoal = _hasGoal && Vec2.Distance(s.Position, _goal) < 30f;
            if (_hasGoal && !atGoal)
            {
                Steer(s, c, GoTo(s, _goal));
                c.Throttle = 1f;
            }
            else if (!_hasGoal && dist < Range(TooClose))
            {
                // Nowhere good to go: back away, sliding sideways.
                float away = ArenaMath.AngleTo(enemy, s.Position);
                Steer(s, c, Navigate(s, away + _dodge * 40f));
                c.Throttle = 1f;
            }
            else
            {
                // In the nest (or the hide): plant, nose toward the enemy.
                c.Throttle = 0f;
                Steer(s, c, ArenaMath.AngleTo(s.Position, enemy));
            }

            if (SecondsSinceSeen(s) > 2.5f) { c.TurretTurn = 0f; return; }

            bool closeThreat = dist < 320f;
            float speed = closeThreat ? Info.MachineGun.ProjectileSpeed : Info.MainGun.ProjectileSpeed;
            ArenaMath.LeadAngle(s.Position, enemy, TargetVel, speed, out float lead);
            float off = Aim(s, c, lead);

            bool fresh = SecondsSinceSeen(s) < 0.5f;
            bool clear = ClearLine(s.Position, enemy);
            if (!fresh || !clear) return;

            // Only shoot from safety: steady (nearly still) and not being rushed, or point-blank self-defense.
            bool steady = MathF.Abs(s.Speed) < 30f;
            if (steady && !hiding && dist >= 380f && MathF.Abs(off) < 1.5f && s.MainGunReady) c.FireMainGun = true;
            if (closeThreat && MathF.Abs(off) < 4f && s.MainGunReady) c.FireMainGun = true;
            if (closeThreat && MathF.Abs(off) < 6f) c.FireMachineGun = true;
        }

        /// <summary>A spot with a clear long shot at the enemy, near cover if possible, not far to drive.</summary>
        private bool FindNest(ISensors s, Vec2 enemy, out Vec2 best)
        {
            float want = MathF.Min(Range(NestRange), MathF.Max(Info.ArenaWidth, Info.ArenaHeight) * 0.6f);
            return Best(s, enemy, out best, (p, travel, toEnemy) =>
            {
                if (toEnemy < Range(TooClose) || !ClearLine(p, enemy)) return float.MaxValue;
                return travel * 0.8f + MathF.Abs(toEnemy - want) * 0.7f + CoverDistance(p) * 0.35f;
            });
        }

        /// <summary>A spot with cover between it and the enemy, as far from the enemy as is handy.</summary>
        private bool FindHide(ISensors s, Vec2 enemy, out Vec2 best)
        {
            return Best(s, enemy, out best, (p, travel, toEnemy) =>
            {
                if (ClearLine(p, enemy, 14f)) return float.MaxValue;
                return travel + MathF.Max(0f, 650f - toEnemy) * 1.2f;
            });
        }

        private bool Best(ISensors s, Vec2 enemy, out Vec2 result, Func<Vec2, float, float, float> score)
        {
            Vec2 best = s.Position;
            float bestScore = float.MaxValue;
            float m = 70f;
            for (int ring = 0; ring < 5; ring++)
            {
                float r = ring * 140f;
                int count = ring == 0 ? 1 : 16;
                for (int i = 0; i < count; i++)
                {
                    Vec2 p = s.Position + Vec2.FromAngle(i * 22.5f, r);
                    Consider(p);
                }
            }
            // Spots tucked beside each piece of cover still standing (Info.Cover is live: destroyed chunks drop out of it).
            foreach (ArenaRect box in Info.Cover)
            {
                Vec2 ctr = box.Center;
                float hx = (box.MaxX - box.MinX) * 0.5f + 70f, hy = (box.MaxY - box.MinY) * 0.5f + 70f;
                for (int i = 0; i < 8; i++)
                {
                    float a = i * 45f * ArenaMath.DegToRad;
                    Consider(new Vec2(ctr.X + MathF.Cos(a) * hx, ctr.Y + MathF.Sin(a) * hy));
                }
            }
            result = best;
            return bestScore < float.MaxValue;

            void Consider(Vec2 p)
            {
                if (p.X < m || p.Y < m || p.X > Info.ArenaWidth - m || p.Y > Info.ArenaHeight - m) return;
                if (InCover(p, 45f)) return;
                float sc = score(p, Vec2.Distance(s.Position, p), Vec2.Distance(p, enemy));
                if (sc < bestScore) { bestScore = sc; best = p; }
            }
        }

        private float CoverDistance(Vec2 p)
        {
            float best = 400f;
            foreach (ArenaRect r in Info.Cover)
            {
                float dx = MathF.Max(0f, MathF.Max(r.MinX - p.X, p.X - r.MaxX));
                float dy = MathF.Max(0f, MathF.Max(r.MinY - p.Y, p.Y - r.MaxY));
                best = MathF.Min(best, MathF.Sqrt(dx * dx + dy * dy));
            }
            return best;
        }
    }
}
