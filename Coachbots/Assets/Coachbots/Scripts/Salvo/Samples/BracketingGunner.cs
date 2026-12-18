using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>How good the computer gunners are (the player's choice in a local game, the host's online).</summary>
    public enum SalvoSkill : byte { Easy = 0, Normal = 1, Hard = 2 }

    /// <summary>
    /// Shared base for the sample SALVO gunners. It aims the way a person would: pick a target, take a first guess at
    /// the power, then walk the shots in from where they came down. Subclasses choose who to shoot at, the angle, the
    /// item and what to buy. <see cref="Skill"/> sets how well it allows for the wind and how steady its hand is.
    /// </summary>
    public abstract class BracketingGunner : ISalvoGunner, ISalvoShopper
    {
        /// <summary>The cannon being shot at, or -1.</summary>
        protected int Target = -1;
        /// <summary>How far from the target the last report came down (a large number before any).</summary>
        protected float LastMiss = float.MaxValue;

        private readonly List<float> _powers = new List<float>();
        private readonly List<float> _distances = new List<float>();
        private float _angle = -1f;
        private int _seen;
        private int _missStreak, _angleStep;
        private bool _pending;
        private int _pendingTarget;
        private float _pendingAngle, _pendingPower;
        private Random _hand = new Random(1);

        public SalvoSkill Skill = SalvoSkill.Normal;
        /// <summary>How much of the wind it allows for, and how far its power can be off, as a share.</summary>
        private float WindSense => Skill == SalvoSkill.Hard ? 1f : Skill == SalvoSkill.Normal ? 0.6f : 0f;
        private float Shake => Skill == SalvoSkill.Hard ? 0f : Skill == SalvoSkill.Normal ? 0.04f : 0.12f;

        public virtual void OnRoundStart(SalvoRoundInfo info)
        {
            Target = -1; LastMiss = float.MaxValue; _angle = -1f; _seen = 0; _pending = false; _missStreak = 0; _angleStep = 0;
            _powers.Clear(); _distances.Clear();
            // The same for the same seat, round and field, so a seeded series always plays the same.
            float sum = 0f;
            foreach (SalvoCannonView c in info.Cannons) sum += c.X;
            _hand = new Random(info.Me * 7919 + info.Round * 104729 + (int)sum);
        }

        public virtual void OnShop(ISalvoShop shop) { }

        /// <summary>The angle to use against a target to the right (mirrored for targets on the left). Default 55.</summary>
        protected virtual float BaseAngle(ISalvoView v, SalvoCannonView target)
        {
            // Lob higher when a hill stands between us.
            float top = MathF.Max(v.Me.Y, target.Y);
            float lo = MathF.Min(v.Me.X, target.X), hi = MathF.Max(v.Me.X, target.X);
            for (float x = lo; x < hi; x += 20f) if (v.HeightAt(x) > top + 120f) return 70f;
            return 55f;
        }

        /// <summary>What to fire this volley. Default: the basic shell.</summary>
        protected virtual SalvoItem ChooseItem(ISalvoView v, SalvoCannonView target) => SalvoItem.Basic;

        /// <summary>An action instead of a shot, or Skip to shoot. Default: dig out when buried, repair when low.</summary>
        protected virtual SalvoOrder ChooseAction(ISalvoView v)
        {
            if (v.Me.Buried && v.Count(SalvoItem.Digout) > 0) return SalvoOrder.Use(SalvoItem.Digout);
            if (v.Me.Health < 35f && v.Count(SalvoItem.RepairKit) > 0) return SalvoOrder.Use(SalvoItem.RepairKit);
            return SalvoOrder.Skip;
        }

        public SalvoOrder OnVolley(ISalvoView v)
        {
            Learn(v);
            SalvoOrder action = ChooseAction(v);
            if (action.Fire) return action;

            int want = Target >= 0 && v.Cannons[Target].Alive ? Switch(v) : PickTarget(v);
            if (want != Target) { Target = want; ResetAim(); _missStreak = 0; _angleStep = 0; }
            if (Target < 0) return SalvoOrder.Skip;
            SalvoCannonView t = v.Cannons[Target];
            bool right = t.X > v.Me.X;
            // Four misses in a row: something (a hill, a crater wall) is in the way, so try another arc.
            if (_missStreak >= 4) { _missStreak = 0; _angleStep++; }
            float a = BaseAngle(v, t) + AngleSteps[_angleStep % AngleSteps.Length];
            float angle = right ? a : 180f - a;
            if (angle != _angle) { ResetAim(); _angle = angle; }

            // Aim as if the air were still: the wind's push this volley comes off the distance (as much of it as it can judge).
            float dir = right ? 1f : -1f, dist = MathF.Abs(t.X - v.Me.X);
            float guess = NextPower(v, dist, a);
            float power = NextPower(v, MathF.Max(20f, dist - dir * Drift(v.Wind, a, guess) * WindSense), a);
            if (Shake > 0f) power = MathF.Max(5f, MathF.Min(100f, power * (1f + Shake * (2f * (float)_hand.NextDouble() - 1f))));
            _pending = true; _pendingTarget = Target; _pendingAngle = angle; _pendingPower = power;
            return SalvoOrder.Shot(angle, power, ChooseItem(v, t));
        }

        private static readonly float[] AngleSteps = { 0f, 15f, -15f, 25f };

        private void ResetAim() { _powers.Clear(); _distances.Clear(); LastMiss = float.MaxValue; }

        /// <summary>How far the wind carries a shell sideways in its flight (positive = right): what practice would teach about this gun.</summary>
        private static float Drift(float wind, float angle, float power)
        {
            float seconds = 2f * (power / 100f * 850f) * MathF.Sin(angle * MathF.PI / 180f) / 300f;
            return 0.5f * 4f * wind * seconds * seconds;
        }

        /// <summary>Lower = shot at sooner. Default: the nearest.</summary>
        protected virtual float TargetScore(ISalvoView v, SalvoCannonView c) => MathF.Abs(c.X - v.Me.X);

        /// <summary>The target for this volley while the current one still stands. Default: stay on it.</summary>
        protected virtual int Switch(ISalvoView v) => Target;

        protected int PickTarget(ISalvoView v)
        {
            int best = -1; float low = float.MaxValue;
            foreach (SalvoCannonView c in v.Cannons)
            {
                if (!c.Alive || c.Team == v.Me.Team) continue;
                float d = TargetScore(v, c);
                if (d < low) { low = d; best = c.Index; }
            }
            return best;
        }

        /// <summary>Reads the report of the shot fired last volley, if it was aimed at the current target.</summary>
        private void Learn(ISalvoView v)
        {
            if (v.MyShots.Count <= _seen) { _pending = false; return; }
            SalvoShotReport r = v.MyShots[v.MyShots.Count - 1];
            _seen = v.MyShots.Count;
            if (!_pending) return;
            _pending = false;
            if (_pendingTarget != Target || _pendingAngle != _angle) return;
            if (r.Outcome != SalvoShotOutcome.Landed && r.Outcome != SalvoShotOutcome.OffMap) return;
            SalvoCannonView t = v.Cannons[Target];
            float dir = t.X > v.Me.X ? 1f : -1f;
            _powers.Add(_pendingPower);
            float lob = _pendingAngle > 90f ? 180f - _pendingAngle : _pendingAngle;
            _distances.Add((r.Landing.X - v.Me.X - Drift(r.Wind, lob, _pendingPower) * WindSense) * dir);
            LastMiss = MathF.Abs(r.Landing.X - t.X);
            _missStreak = LastMiss > 40f ? _missStreak + 1 : 0;
        }

        private float NextPower(ISalvoView v, float want, float angle)
        {
            float p;
            int n = _powers.Count;
            if (n == 0)
            {
                // First guess: range grows with the square of power; call a 45-degree full-power shot one map wide.
                float s = MathF.Sin(2f * angle * MathF.PI / 180f);
                p = 100f * MathF.Sqrt(want / (v.MapWidth * MathF.Max(0.3f, s)));
            }
            else
            {
                float p1 = _powers[n - 1], d1 = _distances[n - 1];
                if (n >= 2 && MathF.Abs(d1 - _distances[n - 2]) > 1f)
                    p = p1 + (want - d1) * (p1 - _powers[n - 2]) / (d1 - _distances[n - 2]);
                else if (d1 > 10f) p = p1 * MathF.Sqrt(want / d1);
                else p = p1 + 15f;
                float change = p - p1;
                if (change > 25f) p = p1 + 25f;
                if (change < -25f) p = p1 - 25f;
            }
            if (float.IsNaN(p)) p = 50f;
            return MathF.Max(5f, MathF.Min(100f, p));
        }
    }
}
