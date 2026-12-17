using System;

namespace Coachbots.Punch
{
    /// <summary>
    /// The computer's corner (phase 7), engine-free and deterministic: each round's plan from the opponent's style (its
    /// round plans, or the mirror's copy of your last round), a couple of reactions mid-round, and the bark that goes
    /// with every change. The bark is audible on purpose (design): a fair tell against the computer.
    /// </summary>
    public sealed class PunchCpuCorner
    {
        private readonly int _fighter;
        private readonly PunchStyle _style;
        private readonly Random _rng;
        private int _nextBarkTick;
        private bool _clinchCalled, _goCalled, _elbowsCalled, _handsCalled;
        /// <summary>The other corner's plan as it stood in the round just fought (the mirror copies it).</summary>
        private PunchOrders _theirsLastRound;

        public PunchCpuCorner(int fighter, PunchStyle style, int seed)
        {
            _fighter = fighter;
            _style = style ?? PunchStyle.Standard;
            _rng = new Random(seed * 31 + fighter);
        }

        /// <summary>The plan for round <paramref name="round"/> (1-based) before it starts, and what the corner shouts.</summary>
        public PunchOrders PlanFor(PunchMatch m, int round, out CornerLine bark)
        {
            PunchFighter me = m.Fighters[_fighter], them = m.Fighters[1 - _fighter];
            PunchOrders plan;
            if (_style.Mirror && round >= 2)
            {
                // Whatever the other corner had its fighter do last round, done back at it.
                plan = (_theirsLastRound ?? them.Orders).Clone();
                plan.GetUpAtCount = 0;
            }
            else if (_style.RoundPlans.Length > 0) plan = _style.RoundPlans[(round - 1) % _style.RoundPlans.Length].Clone();
            else plan = RandomPlan();
            // Hurt badly: the corner protects its fighter first (not the mirror, which only copies).
            if (!_style.Mirror && round > 1 && me.Health < 0.35f * m.Config.MaxHealth)
            {
                plan.Guard = Guard.High; plan.Focus = Focus.ClinchWhenHurt;
                if (plan.Aggression > Aggression.Steady) plan.Aggression = Aggression.Steady;
            }
            _clinchCalled = _goCalled = _elbowsCalled = _handsCalled = false;
            _nextBarkTick = m.Tick + 6 * m.Config.TickRate;
            bark = Bark(plan);
            return plan;
        }

        /// <summary>Called every tick in a round: a new order and its bark when the fight calls for one, else null.</summary>
        public PunchOrders During(PunchMatch m, out CornerLine bark)
        {
            bark = default;
            PunchFighter me = m.Fighters[_fighter], them = m.Fighters[1 - _fighter];
            if (m.Phase == PunchPhase.Fighting) _theirsLastRound = them.Orders;
            if (m.Phase != PunchPhase.Fighting || m.Tick < _nextBarkTick || _style.Mirror) return null;
            if (me.Down || them.Down) return null;
            PunchOrders now = (me.PendingOrders ?? me.Orders).Clone();
            PunchConfig c = m.Config;
            if (!_clinchCalled && me.Health < 0.3f * c.MaxHealth)
            {
                _clinchCalled = true;
                now.Focus = Focus.ClinchWhenHurt; now.Guard = Guard.High;
                if (now.Aggression > Aggression.Patient) now.Aggression = Aggression.Patient;
            }
            else if (!_goCalled && them.Stamina < 0.2f * c.MaxStamina && me.Stamina > 0.4f * c.MaxStamina)
            {
                _goCalled = true;
                now.Aggression = Aggression.Pressure; now.Focus = Focus.GoForKO; now.Tempo = Tempo.Busy;
            }
            else if (_style.Adapts && !_elbowsCalled && me.Ribs[0] + me.Ribs[1] > 0.3f && now.Guard != Guard.Low)
            {
                _elbowsCalled = true;
                now.Guard = Guard.Low; // they're going downstairs: elbows in
            }
            else if (_style.Adapts && !_handsCalled && me.Eye[0] + me.Eye[1] > 0.5f && now.Guard != Guard.High)
            {
                _handsCalled = true;
                now.Guard = Guard.High;
            }
            else return null;
            if (!m.GiveOrders(_fighter, now, out _)) return null;
            _nextBarkTick = m.Tick + 15 * c.TickRate;
            bark = Bark(now);
            return now;
        }

        private PunchOrders RandomPlan()
        {
            var o = new PunchOrders
            {
                Guard = (Guard)_rng.Next(3),
                Aggression = (Aggression)(1 + _rng.Next(3)),
                Target = (Target)_rng.Next(3),
                Range = (RangePref)_rng.Next(3),
                Tempo = (Tempo)_rng.Next(3),
            };
            if (_rng.Next(3) == 0) o.Focus = (Focus)(1 + _rng.Next(4));
            return o;
        }

        private static CornerLine L(string text, string ph) => new CornerLine { Text = text, Phonemes = ph };

        /// <summary>What the corner shouts for a plan: its most telling part.</summary>
        public static CornerLine Bark(PunchOrders p)
        {
            switch (p.Focus)
            {
                case Focus.ClinchWhenHurt: return L("Tie him up!", "T AY1 _ HH IH M _ AH1 P");
                case Focus.GoForKO: return L("Take his head off!", "T EY1 K _ HH IH Z _ HH EH1 D _ AO1 F");
                case Focus.CounterRight: return L("Wait for the right, then fire back!", "W EY1 T _ F ER _ DH AH _ R AY1 T _ _ DH EH N _ F AY1 ER _ B AE1 K");
                case Focus.WorkJab: return L("Jab! Jab! Jab!", "JH AE1 B _ JH AE1 B _ JH AE1 B");
                case Focus.CircleLeft: return L("Move left!", "M UW1 V _ L EH1 F T");
                case Focus.CircleRight: return L("Move right!", "M UW1 V _ R AY1 T");
                case Focus.StayOffRopes: return L("Off the ropes!", "AO1 F _ DH AH _ R OW1 P S");
            }
            if (p.Guard == Guard.Low && p.Target != Target.Body && p.Aggression < Aggression.Pressure) return L("Elbows in! Protect the body!", "EH1 L B OW Z _ IH1 N _ _ P R AH T EH1 K T _ DH AH _ B AA1 D IY");
            if (p.Aggression == Aggression.AllOut) return L("Empty the tank!", "EH1 M P T IY _ DH AH _ T AE1 NG K");
            if (p.Target == Target.Body) return L("Go to the body!", "G OW1 _ T UW _ DH AH _ B AA1 D IY");
            if (p.Target == Target.Head) return L("Head hunt!", "HH EH1 D _ HH AH1 N T");
            if (p.Aggression == Aggression.Pressure) return L("Walk him down!", "W AO1 K _ HH IH M _ D AW1 N");
            if (p.Aggression == Aggression.Survive) return L("Just survive!", "JH AH1 S T _ S ER V AY1 V");
            if (p.Aggression == Aggression.Patient) return L("Patience! Pick your shots!", "P EY1 SH AH N S _ _ P IH1 K _ Y AO R _ SH AA1 T S");
            if (p.Range == RangePref.Inside) return L("Get on his chest!", "G EH T _ AA N _ HH IH Z _ CH EH1 S T");
            if (p.Range == RangePref.Outside) return L("Stay long! Use your legs!", "S T EY1 _ L AO1 NG _ _ Y UW1 Z _ Y AO R _ L EH1 G Z");
            if (p.Guard == Guard.High) return L("Hands up!", "HH AE1 N D Z _ AH1 P");
            if (p.Guard == Guard.Low) return L("Elbows in!", "EH1 L B OW Z _ IH1 N");
            return L("Box him! Stay smart!", "B AA1 K S _ HH IH M _ _ S T EY1 _ S M AA1 R T");
        }
    }
}
