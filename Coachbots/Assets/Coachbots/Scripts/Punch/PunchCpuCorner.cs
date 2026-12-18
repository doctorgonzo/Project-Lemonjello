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
        /// <summary>Already shouted about the stun going on now (phase 9): theirs, or ours.</summary>
        private bool _finishCalled, _saveCalled;
        /// <summary>The last foul on its fighter it yelled at the ref about (phase 10).</summary>
        private int _complainedAt = -1;
        /// <summary>The other corner's plan as it stood in the round just fought (the mirror copies it).</summary>
        private PunchOrders _theirsLastRound;
        /// <summary>The plan he's meant to be on: the round's, with what the corner has changed since. What was shouted about a
        /// stun isn't part of it.</summary>
        private PunchOrders _standing;
        /// <summary>A stun's orders ("tie him up", "finish him") are in force; and when the heads cleared (-1: they haven't).</summary>
        private bool _panicked;
        private int _clearSince = -1;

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
            _standing = plan.Clone(); _panicked = false; _clearSince = -1;
            _clinchCalled = _goCalled = _elbowsCalled = _handsCalled = _finishCalled = _saveCalled = false;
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
            if (!me.Stunned) _saveCalled = false;
            if (!them.Stunned) _finishCalled = false;
            if (m.Phase != PunchPhase.Fighting || me.Down || them.Down) return null;
            PunchConfig c = m.Config;
            // A stun can't wait for the next bark: the moment decides the fight (phase 9). Even the mirror shouts these.
            PunchOrders now = (me.PendingOrders ?? me.Orders).Clone();
            now.Complain = FoulKind.None; // words for the ref are said once
            _standing ??= now.Clone(); // (nobody asked for a round plan first)
            if (me.Stunned && !_saveCalled)
            {
                now.Focus = Focus.ClinchWhenHurt; now.Guard = Guard.High;
                if (now.Aggression > Aggression.Patient) now.Aggression = Aggression.Survive;
                PunchOrders saved = Shout(m, now, L("Tie him up! Hold on!", "T AY1 _ HH IH M _ AH1 P _ _ HH OW1 L D _ AA1 N"), out bark);
                _saveCalled = saved != null; // the cooldown may hold it: try again next tick
                _panicked |= _saveCalled;
                return saved;
            }
            if (them.Stunned && !_finishCalled && !me.Stunned)
            {
                now.Focus = Focus.GoForKO; if (now.Aggression < Aggression.Pressure) now.Aggression = Aggression.Pressure;
                PunchOrders finish = Shout(m, now, L("He's hurt! Finish him!", "HH IY Z _ HH ER1 T _ _ F IH1 N IH SH _ HH IH M"), out bark);
                _finishCalled = finish != null;
                _panicked |= _finishCalled;
                return finish;
            }
            // Both heads clear for a moment: back to the plan. (Those orders used to stand for the rest of the round, so a
            // body puncher stunned once head-hunted or clung on till the bell.) The mirror goes back to his copy too.
            _clearSince = me.Stunned || them.Stunned ? -1 : _clearSince < 0 ? m.Tick : _clearSince;
            if (_panicked && _clearSince >= 0 && m.Tick - _clearSince >= (int)(c.CornerSettleSeconds * c.TickRate))
            {
                PunchOrders back = _standing.Clone();
                back.Complain = FoulKind.None;
                if (m.GiveOrders(_fighter, back, out _))
                {
                    _panicked = false;
                    _nextBarkTick = m.Tick + 6 * c.TickRate;
                    bark = L("Back to work!", "B AE1 K _ T UW _ W ER1 K");
                    return back;
                }
            }
            // A foul on its fighter: the corner's at the ref right away (phase 10), seen or not.
            FoulKind foul = FoulKind.None;
            int at = -1;
            for (int k = 1; k <= (int)FoulKind.Late; k++)
                if (them.LastFoulTick[k] > at) { at = them.LastFoulTick[k]; foul = (FoulKind)k; }
            if (foul != FoulKind.None && at > _complainedAt && m.Tick - at < m.Config.TickRate * 2)
            {
                _complainedAt = at;
                if (_rng.NextDouble() < 0.6)
                {
                    // Words for the ref: the plan stays as it is, and the corner's next call isn't held back by them.
                    now.Complain = foul;
                    if (m.GiveOrders(_fighter, now, out _)) { bark = AtTheRef(foul); return now; }
                }
            }
            if (m.Tick < _nextBarkTick || _style.Mirror || _panicked) return null;
            // Phase 12: a showman's corner lets him play to the crowd when he's well ahead, and reins him in when he isn't.
            if (_style.Showboat)
            {
                bool want = me.Health - them.Health > 0.3f * c.MaxHealth && !me.Stunned;
                if (want != now.Showboat)
                {
                    now.Showboat = want;
                    if (m.GiveOrders(_fighter, now, out _))
                    {
                        _standing = now.Clone();
                        _nextBarkTick = m.Tick + 8 * c.TickRate;
                        bark = want ? L("He's got nothing! Give 'em a show!", "HH IY Z _ G AA1 T _ N AH1 TH IH NG _ _ G IH1 V _ EH M _ AH _ SH OW1")
                                    : L("Enough! Hands up and fight!", "IH N AH1 F _ _ HH AE1 N D Z _ AH1 P _ AE N D _ F AY1 T");
                        return now;
                    }
                }
            }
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
            _standing = now.Clone();
            _nextBarkTick = m.Tick + 15 * c.TickRate;
            bark = Bark(now);
            return now;
        }

        private static CornerLine AtTheRef(FoulKind k) => k switch
        {
            FoulKind.LowBlow => L("Ref! Watch the low blows!", "R EH1 F _ _ W AA1 CH _ DH AH _ L OW1 _ B L OW1 Z"),
            FoulKind.Headbutt => L("Ref! He's using his head!", "R EH1 F _ _ HH IY Z _ Y UW1 Z IH NG _ HH IH Z _ HH EH1 D"),
            FoulKind.Rabbit => L("Ref! Back of the head!", "R EH1 F _ _ B AE1 K _ AH V _ DH AH _ HH EH1 D"),
            FoulKind.HoldHit => L("Ref! He's holding and hitting!", "R EH1 F _ _ HH IY Z _ HH OW1 L D IH NG _ AH N D _ HH IH1 T IH NG"),
            FoulKind.Late => L("Ref! That was after the bell!", "R EH1 F _ _ DH AE T _ W AA Z _ AE1 F T ER _ DH AH _ B EH1 L"),
            _ => L("Ref! He's holding!", "R EH1 F _ _ HH IY Z _ HH OW1 L D IH NG"),
        };

        private PunchOrders Shout(PunchMatch m, PunchOrders now, CornerLine line, out CornerLine bark)
        {
            bark = default;
            if (!m.GiveOrders(_fighter, now, out _)) return null;
            _nextBarkTick = m.Tick + 15 * m.Config.TickRate;
            bark = line;
            return now;
        }

        /// <summary>What an ordinary corner might ask for on top of the plan. (Combinations aren't here: whose corner calls them is the designer's to say.)</summary>
        private static readonly Focus[] Focuses =
        {
            Focus.CounterRight, Focus.WorkJab, Focus.GoForKO, Focus.ClinchWhenHurt, Focus.CircleRight, Focus.StayOffRopes, Focus.Parry, Focus.CounterJab, Focus.CounterHook,
        };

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
            if (_rng.Next(3) == 0) o.Focus = Focuses[_rng.Next(Focuses.Length)];
            int head = _rng.Next(6);
            if (head == 0) o.Head = HeadMove.Weave; else if (head == 1) o.Head = HeadMove.Still;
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
                case Focus.Parry: return L("Catch and shoot!", "K AE1 CH _ AH N D _ SH UW1 T");
                case Focus.CounterJab: return L("Time the jab!", "T AY1 M _ DH AH _ JH AE1 B");
                case Focus.CounterHook: return L("Under the hook and back!", "AH1 N D ER _ DH AH _ HH UH1 K _ AH N D _ B AE1 K");
                case Focus.CounterAny: return L("Make him miss! Make him pay!", "M EY1 K _ HH IH M _ M IH1 S _ _ M EY1 K _ HH IH M _ P EY1");
            }
            // The mirror can be handed these by your own corner: they're told like the rest.
            if (p.Combo == ComboStyle.Combos) return L("Punches in bunches!", "P AH1 N CH IH Z _ IH N _ B AH1 N CH IH Z");
            if (p.Combo == ComboStyle.Singles) return L("One at a time! Make it count!", "W AH1 N _ AE T _ AH _ T AY1 M _ _ M EY1 K _ IH T _ K AW1 N T");
            if (p.Dirty != DirtyLevel.Clean) return L("Rough him up!", "R AH1 F _ HH IH M _ AH1 P");
            if (p.Showboat) return L("Give 'em a show!", "G IH1 V _ EH M _ AH _ SH OW1");
            if (p.Head == HeadMove.Weave) return L("Move your head!", "M UW1 V _ Y AO R _ HH EH1 D");
            if (p.Head == HeadMove.Still) return L("Plant your feet!", "P L AE1 N T _ Y AO R _ F IY1 T");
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
