using System;

namespace Coachbots.Punch
{
    /// <summary>
    /// The fighters' decisions: when to punch and with what, how to react to the other fighter's wind-up, and when to
    /// clinch. Everything reads the fighter's standing orders: the fighter always tries to do what its corner said, and
    /// falls short only where its body can't (stamina, damage, the ropes behind it).
    /// </summary>
    public sealed partial class PunchMatch
    {
        // ------------------------------------------------------------ order numbers

        private static float TempoRate(Tempo t) => t == Tempo.Slow ? 0.55f : t == Tempo.Busy ? 2.1f : 1.25f;

        private static float AggressionRate(Aggression a) => a switch
        {
            Aggression.Survive => 0.25f, Aggression.Patient => 0.65f, Aggression.Pressure => 1.3f, Aggression.AllOut => 1.75f, _ => 1f,
        };

        /// <summary>Stamina a fighter keeps in reserve before it stops throwing (outside counters).</summary>
        private static float Reserve(Aggression a) => a switch
        {
            Aggression.Survive => 40f, Aggression.Patient => 28f, Aggression.Pressure => 10f, Aggression.AllOut => 0f, _ => 18f,
        };

        /// <summary>The chance a fighter reacts at all to a punch coming (before reaction time and eyes decide if it's in time).</summary>
        /// <summary>The counter focuses (phase 9): which of the opponent's punches this fighter is waiting on.</summary>
        public static bool IsCounterFocus(Focus f) => f == Focus.CounterRight || f == Focus.CounterJab || f == Focus.CounterHook || f == Focus.CounterAny;

        public static bool WaitsOn(Focus f, PunchType t) => f switch
        {
            Focus.CounterRight => t == PunchType.Cross || t == PunchType.RearHook || t == PunchType.RearBodyHook || t == PunchType.Uppercut,
            Focus.CounterJab => t == PunchType.Jab,
            Focus.CounterHook => t == PunchType.LeadHook || t == PunchType.RearHook || t == PunchType.LeadBodyHook || t == PunchType.RearBodyHook,
            Focus.CounterAny => true,
            _ => false,
        };

        /// <summary>The head movement it's actually doing: weaving needs legs and a clear head.</summary>
        public HeadMove HeadOf(PunchFighter f) =>
            f.Orders.Head == HeadMove.Weave && (f.Stunned || f.Stamina < _cfg.WeaveMinStamina) ? HeadMove.Move : f.Orders.Head;

        private float ReactChance(PunchFighter d, PunchFighter a, Side side, bool head, PunchType type)
        {
            float c = 0.65f + d.Style.React;
            // A southpaw's punches come from where an orthodox fighter doesn't look, unless it circles to its left (away from his power hand).
            if (a.Style.Southpaw && !d.Style.Southpaw) c += d.Orders.Focus == Focus.CircleLeft ? 0.08f : -0.22f;
            if (d.Orders.Guard == Guard.High && head) c += 0.12f;
            if (d.Orders.Guard == Guard.Low && !head) c += 0.12f;
            c += d.Orders.Aggression switch
            {
                Aggression.Survive => 0.25f, Aggression.Patient => 0.14f, Aggression.Pressure => -0.1f, Aggression.AllOut => -0.25f, _ => 0f,
            };
            if (head && ((d.Orders.Focus == Focus.ProtectLeft && side == Side.Left) || (d.Orders.Focus == Focus.ProtectRight && side == Side.Right))) c += 0.2f;
            if (WaitsOn(d.Orders.Focus, type)) c += _cfg.CounterFocusReact; // watching for that one
            if (d.Orders.Focus == Focus.Parry) c += 0.05f;
            if (HeadOf(d) == HeadMove.Weave) c += 0.05f;
            // The second and third come too fast to read, unless it's the same called combination every time: that he's seen before.
            if (a.ComboStep > 0) c *= a.Orders.Combo == ComboStyle.Combos && a.Orders.Pattern != 0 ? _cfg.PatternReact : _cfg.ComboReact;
            if (d.Stunned) c *= _cfg.StunReactFactor;
            return c;
        }

        private static bool Circling(PunchFighter f) => f.Orders.Focus == Focus.CircleLeft || f.Orders.Focus == Focus.CircleRight;

        /// <summary>The way to circle to get away from this man's power hand: his right hand is on your left, so go right; a southpaw's is the other side.</summary>
        public static Focus AwayFrom(PunchFighter f) => f.Style.Southpaw ? Focus.CircleLeft : Focus.CircleRight;

        // ------------------------------------------------------------ punching

        private void TryPunch(PunchFighter f, PunchFighter o)
        {
            if (o.Down || o.State == FighterState.Clinch) { f.ComboLeft = 0; f.ComboStep = 0; return; }
            float dist = CVec.Distance(f.Position, o.Position);
            if (f.ComboLeft > 0) { ContinueCombo(f, o, dist); return; }
            f.ComboStep = 0;
            bool counterReady = f.CounterReadyUntil >= Tick;

            PunchSpec p;
            bool counter = false;
            // Waiting on that punch: fire every time. Waiting on another one: mostly let it go and keep waiting.
            float fire = WaitsOn(f.Orders.Focus, f.CounterAgainst) ? 0.95f : IsCounterFocus(f.Orders.Focus) ? 0.2f : f.Orders.Focus == Focus.Parry ? 0.7f : 0.55f;
            if (counterReady && _rng.Chance(fire + f.Style.CounterInstinct))
            {
                // Make them pay for missing, with the punch that fits what he made miss.
                p = _cfg.Punch(CounterPunch(f, dist));
                counter = true;
                f.CounterReadyUntil = -1;
            }
            else
            {
                float rate = TempoRate(f.Orders.Tempo) * AggressionRate(f.Orders.Aggression);
                if (IsCounterFocus(f.Orders.Focus)) rate *= 0.6f;      // waits for them to miss
                if (o.State == FighterState.Recover) rate *= 2.5f;      // an opening
                if (o.Stunned) rate *= 1.6f;                            // he's hurt: jump on him
                if (HeadOf(f) == HeadMove.Weave) rate *= _cfg.WeavePunchRate;
                if (f.Orders.Head == HeadMove.Still) rate *= _cfg.StillPunchRate;
                if (f.Stunned && f.Orders.Aggression != Aggression.AllOut) rate *= _cfg.StunPunchRate; // unless told to fire back
                if (f.Orders.Combo == ComboStyle.Combos) rate *= _cfg.ComboStartRate;   // fewer starts, more punches each
                else if (f.Orders.Combo == ComboStyle.Singles) rate *= _cfg.SinglesRate;
                if (!_rng.Chance(rate * _cfg.Dt)) return;
                p = ChoosePunch(f, o, dist);
                if (p == null) return;
                // Keeping some gas back, unless told to empty the tank (then it throws even with nothing left: slow, soft punches).
                float reserve = Reserve(f.Orders.Aggression) * (f.Orders.Tempo == Tempo.Busy ? 0.5f : f.Orders.Tempo == Tempo.Slow ? 1.3f : 1f);
                if (f.Orders.Aggression != Aggression.AllOut && f.Stamina - p.Stamina < reserve) return;
            }
            int more = 0;
            if (!counter && f.Orders.Combo == ComboStyle.Combos && !f.Stunned)
            {
                // Punches in bunches: the combination he was told, or two to four of his own choosing.
                int n = f.Orders.PatternLength;
                if (n >= 2) p = PatternPunch(f, 0);
                else n = _cfg.ComboMin + (int)(_rng.NextFloat() * (_cfg.ComboMax - _cfg.ComboMin + 1));
                more = Math.Clamp(n, 2, PunchOrders.MaxPattern) - 1;
            }
            if (dist > p.Reach + f.Style.Reach + p.Lunge * 0.8f) return;
            f.ComboLeft = more;
            // The big one comes at the end of a combination, not the start.
            Throw(f, o, p, counter, !counter && more == 0 && WantsHaymaker(f, o, p));
        }

        /// <summary>A punch of the called combination. Told to work the body, the same hands go downstairs ("one-two to
        /// the guts": left to the body, right to the body); told to go upstairs, body hooks come up to the head.</summary>
        private PunchSpec PatternPunch(PunchFighter f, int step)
        {
            PunchType t = f.Orders.PatternAt(step);
            if (f.Orders.Target == Target.Body)
            {
                if (t == PunchType.Jab || t == PunchType.LeadHook) t = PunchType.LeadBodyHook;
                else if (t == PunchType.Cross || t == PunchType.RearHook) t = PunchType.RearBodyHook;
            }
            else if (f.Orders.Target == Target.Head)
            {
                if (t == PunchType.LeadBodyHook) t = PunchType.LeadHook;
                else if (t == PunchType.RearBodyHook) t = PunchType.RearHook;
            }
            return _cfg.Punch(t);
        }

        /// <summary>The next punch of a combination, straight off the last: no waiting, no second thoughts. It stops if
        /// he's hurt, out of range, or has nothing left to throw it with.</summary>
        private void ContinueCombo(PunchFighter f, PunchFighter o, float dist)
        {
            int step = f.ComboStep + 1;
            PunchSpec p = f.Orders.Combo == ComboStyle.Combos && step < f.Orders.PatternLength ? PatternPunch(f, step) : ChoosePunch(f, o, dist);
            bool spent = f.Orders.Aggression != Aggression.AllOut && p != null && f.Stamina < p.Stamina;
            if (p == null || f.Stunned || spent || dist > p.Reach + f.Style.Reach + p.Lunge * 0.8f) { f.ComboLeft = 0; f.ComboStep = 0; return; }
            f.ComboLeft--;
            f.ComboStep = step;
            Throw(f, o, p, false, f.ComboLeft == 0 && WantsHaymaker(f, o, p));
        }

        /// <summary>The counter that fits the opening: over the top off a slip or a parry, hooks and uppercuts coming up from under one.</summary>
        private PunchType CounterPunch(PunchFighter f, float dist)
        {
            if (f.Orders.Target == Target.Body) return PunchType.RearBodyHook;
            bool hookRange = dist <= _cfg.Punch(PunchType.LeadHook).Reach + f.Style.Reach + 10f;
            switch (f.CounterOff)
            {
                case CounterOpening.Duck:
                case CounterOpening.Weave:
                    if (!hookRange) return PunchType.Cross;
                    return _rng.Chance(0.5f) ? PunchType.LeadHook : dist <= _cfg.Punch(PunchType.Uppercut).Reach + f.Style.Reach + 10f ? PunchType.Uppercut : PunchType.RearHook;
                case CounterOpening.Parry:
                case CounterOpening.StepBack:
                    return PunchType.Cross;
                default:
                    return !hookRange || _rng.Chance(0.5f) ? PunchType.Cross : PunchType.RearHook;
            }
        }

        /// <summary>Whether this punch goes out as a haymaker: the KO focus, all-out and a hurt opponent make it likelier.</summary>
        private bool WantsHaymaker(PunchFighter f, PunchFighter o, PunchSpec p)
        {
            if (Tick < f.HaymakerReadyAt || f.Stamina < p.Stamina * _cfg.HaymakerStamina) return false;
            float c = _cfg.HaymakerChance * (p.Type == PunchType.Jab ? 0.4f : 1f);
            if (f.Orders.Focus == Focus.GoForKO) c *= 3f;
            c *= f.Orders.Aggression switch
            {
                Aggression.Survive => 0.2f, Aggression.Patient => 0.5f, Aggression.Pressure => 1.4f, Aggression.AllOut => 1.1f, _ => 1f,
            };
            if (f.Orders.Tempo == Tempo.Slow) c *= 0.7f;
            if (o.Stunned) c *= 4f;
            if (f.Stunned) c *= f.Orders.Aggression == Aggression.AllOut ? 1.5f : 0.3f; // a wild swing to fire back
            return _rng.Chance(Clamp01(c * f.Style.Power));
        }

        private readonly float[] _weights = new float[7];

        private PunchSpec ChoosePunch(PunchFighter f, PunchFighter o, float dist)
        {
            PunchOrders ord = f.Orders;
            float[] w = _weights;
            // Told to go low: it looks for body shots to sneak under.
            bool goingLow = DirtyOf(f) != DirtyLevel.Clean && (f.Orders.Dirty != DirtyLevel.Clean ? f.Orders.Foul : f.Style.Foul) == FoulKind.LowBlow;
            w[(int)PunchType.Jab] = 3f; w[(int)PunchType.Cross] = 2f; w[(int)PunchType.LeadHook] = 1.5f; w[(int)PunchType.RearHook] = 1f;
            w[(int)PunchType.Uppercut] = 0.7f; w[(int)PunchType.LeadBodyHook] = 1f; w[(int)PunchType.RearBodyHook] = 0.8f;

            for (int i = 0; i < w.Length; i++)
            {
                PunchSpec p = _cfg.Punches[i];
                bool head = p.Zone == Zone.Head;
                switch (ord.Target)
                {
                    case Target.Head: if (!head) w[i] *= 0.08f; break;
                    case Target.Body: if (head) w[i] *= p.Type == PunchType.Jab ? 0.35f : 0.1f; else w[i] *= 3f; break;
                    case Target.LeftSide:
                    case Target.RightSide:
                        // Hooks land on the side opposite the hand; straights can be aimed (see PunchSideFor).
                        if (!p.Straight) w[i] *= LandsOn(f, p) == (ord.Target == Target.LeftSide ? Side.Left : Side.Right) ? 3f : 0.25f;
                        break;
                }
                if (ord.Range == RangePref.Inside && !p.Straight) w[i] *= 1.6f;
                if (ord.Range == RangePref.Outside && p.Straight) w[i] *= 1.6f;
                if (ord.Focus == Focus.WorkJab && p.Type == PunchType.Jab) w[i] *= 4f;
                if (ord.Focus == Focus.GoForKO && o.Health < 0.45f * _cfg.MaxHealth) w[i] *= p.Type == PunchType.Jab ? 0.4f : p.Damage >= 10f ? 2.2f : 1f;
                if (o.Stunned && p.Damage >= 10f) w[i] *= 1.8f;                   // hurt: the big shots
                if (goingLow && !head) w[i] *= 2.5f;
                if (f.Style.Adapts) w[i] /= 1f + _cfg.CounterAdaptation * f.Countered[i]; // that one keeps getting countered
                w[i] *= f.Style.PunchBias[i];
                if (dist > p.Reach + f.Style.Reach + p.Lunge * 0.8f) w[i] = 0f; // out of range: not an option this time
            }
            float total = 0f;
            foreach (float x in w) total += x;
            if (total <= 0f) return null;
            float r = _rng.NextFloat() * total;
            for (int i = 0; i < w.Length; i++) { r -= w[i]; if (r < 0f) return _cfg.Punches[i]; }
            return _cfg.Punches[w.Length - 1];
        }

        /// <summary>The side of the opponent a hook or body punch lands on: a left hand lands on their right side.</summary>
        private static Side LandsOn(PunchFighter f, PunchSpec p) => Hand(f, p) == Side.Left ? Side.Right : Side.Left;

        /// <summary>The hand that throws it: a southpaw leads with the right, so every punch swaps hands.</summary>
        private static Side Hand(PunchFighter f, PunchSpec p) => f.Style.Southpaw ? (p.Hand == Side.Left ? Side.Right : Side.Left) : p.Hand;

        private Side PunchSideFor(PunchFighter f, PunchSpec p)
        {
            if (!p.Straight) return LandsOn(f, p);
            if (f.Orders.Target == Target.LeftSide) return _rng.Chance(0.8f) ? Side.Left : Side.Right;
            if (f.Orders.Target == Target.RightSide) return _rng.Chance(0.8f) ? Side.Right : Side.Left;
            return _rng.Chance(0.5f) ? Side.Left : Side.Right;
        }

        private void Throw(PunchFighter f, PunchFighter o, PunchSpec p, bool counter, bool haymaker = false)
        {
            float staminaFrac = Clamp01(f.Stamina / _cfg.MaxStamina);
            float windUp = p.WindUpTicks * (1f + (_cfg.TiredWindUpMultiplier - 1f) * (1f - staminaFrac)) * f.Style.Tell / f.Style.HandSpeed;
            float damage = f.Style.Power;
            if (f.Stamina < p.Stamina) { windUp *= _cfg.EmptyWindUpMultiplier; damage *= _cfg.EmptyDamageMultiplier; } // nothing left: arm punches
            if (counter) windUp *= _cfg.CounterWindUpMultiplier;
            else if (f.ComboLeft > 0 || f.ComboStep > 0) damage *= f.Orders.Combo == ComboStyle.Combos && f.Orders.Pattern != 0 ? _cfg.PatternDamage : _cfg.ComboDamage;
            else if (f.Orders.Combo == ComboStyle.Singles) damage *= _cfg.SinglesDamage;
            float cost = p.Stamina;
            if (haymaker)
            {
                windUp *= _cfg.HaymakerWindUp; damage *= _cfg.HaymakerDamage; cost *= _cfg.HaymakerStamina;
                f.HaymakerReadyAt = Tick + (int)MathF.Round(_cfg.HaymakerCooldownSeconds * _cfg.TickRate);
                f.Stats.HaymakersThrown++;
            }
            // A southpaw's power is the left hand: circling to his left takes you off its line.
            if (f.Style.Southpaw && !o.Style.Southpaw && Hand(f, p) == Side.Left && o.Orders.Focus == Focus.CircleLeft) damage *= 0.7f;
            else if (Circling(o) && p.Hand == Side.Right) damage *= o.Orders.Focus == AwayFrom(f) ? _cfg.CircleAwayDamage : _cfg.CircleDamage; // p.Hand: the rear hand, whichever that is
            int ticks = Math.Max(3, (int)MathF.Round(windUp));

            f.Stats.StaminaSpent += MathF.Min(f.Stamina, cost);
            f.Stamina = MathF.Max(0f, f.Stamina - cost);
            f.State = FighterState.WindUp;
            f.StateTicks = f.StateTotal = ticks;
            f.Punch = p;
            f.PunchSide = PunchSideFor(f, p);
            f.PunchIsCounter = counter;
            f.PunchIsHaymaker = haymaker;
            // Below the belt (phase 10): decided as it's thrown, from the ref's dice.
            f.PunchFoul = p.Zone == Zone.Body && !counter && WillFoul(f, FoulKind.LowBlow, _cfg.LowBlowChance) ? FoulKind.LowBlow : FoulKind.None;
            f.PunchDamageMultiplier = damage;
            f.LungePerTick = p.Lunge / ticks;
            f.Defense = Defense.None;
            f.Stats.Thrown++; f.Stats.ThrownByType[(int)p.Type]++;
            f.Stats.WindUpTicks += ticks; f.Stats.WindUps++;
            Add(PunchEventType.Thrown, f.Index, p.Type, ticks, f.PunchSide);
            if (haymaker) Add(PunchEventType.Haymaker, f.Index, p.Type, ticks, f.PunchSide);
            React(o, f, p, ticks);
        }

        // ------------------------------------------------------------ defence

        private void React(PunchFighter d, PunchFighter a, PunchSpec p, int landsIn)
        {
            if (d.Busy || d.Down || d.State == FighterState.Clinch) return; // mid-punch: can't defend
            bool head = p.Zone == Zone.Head;
            Side side = a.PunchSide;
            if (!_rng.Chance(ReactChance(d, a, side, head, p.Type) * (1f - _cfg.EyeReactChancePenalty * d.Eye[(int)side]))) return;

            // Seeing it coming: base reaction, slower through a damaged eye on that side, and when tired.
            float reaction = _cfg.BaseReactionTicks + _cfg.EyeReactionPenaltyTicks * d.Eye[(int)side]
                             + 4f * (1f - Clamp01(d.Stamina / _cfg.MaxStamina)) + _rng.Range(-2f, 2f) + (d.Stunned ? _cfg.StunReactionTicks : 0f);
            int from = Tick + Math.Max(1, (int)MathF.Round(reaction));
            if (from >= Tick + landsIn) { d.Stats.ReactionsLate++; return; }
            d.Stats.ReactionsInTime++;

            d.Defense = ChooseDefense(d, a, p, head);
            d.Stats.DefensesChosen[(int)d.Defense]++;
            d.DefenseFrom = from;
            d.DefenseUntil = Tick + landsIn + 2;
        }

        private Defense ChooseDefense(PunchFighter d, PunchFighter a, PunchSpec p, bool head)
        {
            PunchOrders ord = d.Orders;
            float block = 1f, slip = 0.6f, stepBack = 0.4f;
            if (ord.Guard == Guard.High && head) block += 1.2f;
            if (ord.Guard == Guard.Low && !head) block += 1.2f;
            if (ord.Aggression == Aggression.Survive || ord.Aggression == Aggression.Patient) stepBack += 0.6f;
            if (ord.Range == RangePref.Outside) stepBack += 0.5f;
            if (ord.Range == RangePref.Inside) stepBack *= 0.3f;
            if (WaitsOn(ord.Focus, p.Type)) slip += 1.5f;           // slipping the one it waits on sets up the counter
            else if (IsCounterFocus(ord.Focus)) slip += 0.8f;        // a counterpuncher slips anyway
            if (ord.Focus == Focus.Parry) block += 1.2f;
            HeadMove headMove = HeadOf(d);
            if (headMove == HeadMove.Weave) slip += 1f;
            if (headMove == HeadMove.Still) { slip = 0f; block += 0.8f; stepBack *= 0.5f; }
            if (d.Stunned) stepBack *= 0.3f;                         // the legs aren't there
            if (ord.Aggression == Aggression.AllOut || ord.Aggression == Aggression.Pressure) slip += 0.3f;
            if (!head) slip = 0f;                                    // can't slip or duck a body shot
            if (NearRopes(d, _cfg.StepBackDistance * 0.5f)) stepBack = 0f; // nowhere to go

            float r = _rng.NextFloat() * (block + slip + stepBack);
            if (r < block) return Defense.Block;
            if (r < block + slip) return p.Straight ? Defense.Slip : Defense.Duck;
            return Defense.StepBack;
        }

        // ------------------------------------------------------------ clinching

        private bool TryClinch(PunchFighter f, PunchFighter o)
        {
            bool wants = f.Orders.Focus == Focus.ClinchWhenHurt || f.Orders.Aggression == Aggression.Survive;
            if (!wants || Tick < f.ClinchCooldownUntil || o.Down || o.State == FighterState.WindUp) return false;
            if (f.Health >= _cfg.ClinchBelowHealth * _cfg.MaxHealth && !f.Stunned) return false;
            if (CVec.Distance(f.Position, o.Position) > _cfg.InsideDistance + 40f) return false;
            int length = ClinchLength; // a strict ref breaks them sooner
            f.State = o.State = FighterState.Clinch;
            f.StateTicks = o.StateTicks = f.StateTotal = o.StateTotal = length;
            f.Defense = o.Defense = Defense.None;
            f.ClinchCooldownUntil = Tick + length + 5 * _cfg.TickRate;
            f.Health = MathF.Min(_cfg.MaxHealth, f.Health + _cfg.ClinchHealth); // catching a breath
            o.Stamina = MathF.Max(0f, o.Stamina - _cfg.ClinchStamina);           // leaned on
            Add(PunchEventType.Clinch, f.Index);
            // Holding on too often: the ref calls it (phase 10).
            if (++f.ClinchesThisRound == HoldingLimit + 1) // called once a round
            {
                f.Stats.FoulsThrown[(int)FoulKind.Holding]++;
                f.LastFoulTick[(int)FoulKind.Holding] = Tick;
                Add(PunchEventType.Foul, f.Index, default, (float)FoulKind.Holding);
                CallFoul(f, FoulKind.Holding, false);
            }
            return true;
        }
    }
}
