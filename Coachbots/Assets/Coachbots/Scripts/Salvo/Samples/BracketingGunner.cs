using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>
    /// Shared base for the sample SALVO gunners. It aims the way a person would: pick a target, take a first guess at
    /// the power, then walk the shots in from where they came down (it gets no physics numbers, only its own shot
    /// reports). Subclasses choose the angle, the item and what to buy.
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

        public virtual void OnRoundStart(SalvoRoundInfo info)
        {
            Target = -1; LastMiss = float.MaxValue; _angle = -1f; _seen = 0; _pending = false; _missStreak = 0; _angleStep = 0;
            _powers.Clear(); _distances.Clear();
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

            if (Target < 0 || !v.Cannons[Target].Alive) { Target = PickTarget(v); ResetAim(); _missStreak = 0; _angleStep = 0; }
            if (Target < 0) return SalvoOrder.Skip;
            SalvoCannonView t = v.Cannons[Target];
            bool right = t.X > v.Me.X;
            // Four misses in a row: something (a hill, a crater wall) is in the way, so try another arc.
            if (_missStreak >= 4) { _missStreak = 0; _angleStep++; }
            float a = BaseAngle(v, t) + AngleSteps[_angleStep % AngleSteps.Length];
            float angle = right ? a : 180f - a;
            if (angle != _angle) { ResetAim(); _angle = angle; }

            float power = NextPower(v, MathF.Abs(t.X - v.Me.X), a);
            _pending = true; _pendingTarget = Target; _pendingAngle = angle; _pendingPower = power;
            return SalvoOrder.Shot(angle, power, ChooseItem(v, t));
        }

        private static readonly float[] AngleSteps = { 0f, 15f, -15f, 25f };

        private void ResetAim() { _powers.Clear(); _distances.Clear(); LastMiss = float.MaxValue; }

        private int PickTarget(ISalvoView v)
        {
            int best = -1; float bestD = float.MaxValue;
            foreach (SalvoCannonView c in v.Cannons)
            {
                if (!c.Alive || c.Team == v.Me.Team) continue;
                float d = MathF.Abs(c.X - v.Me.X);
                if (d < bestD) { bestD = d; best = c.Index; }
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
            _distances.Add((r.Landing.X - v.Me.X) * dir);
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
