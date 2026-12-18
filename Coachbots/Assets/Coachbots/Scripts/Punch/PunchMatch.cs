using System;
using System.Collections.Generic;

namespace Coachbots.Punch
{
    public enum PunchPhase { Fighting, BetweenRounds, Over }

    /// <summary>
    /// One Punch! fight: two AI boxers following their corners' standing orders, round by round.
    /// Deterministic and engine-free: the same seed, starting orders and orders given at the same ticks always give the
    /// same fight. Drive it with <see cref="Step"/> (one tick) while <see cref="Phase"/> is Fighting, then
    /// <see cref="StartNextRound"/> after each round's break, or <see cref="RunToEnd"/>.
    /// The fighters' decisions are in PunchBrain.cs.
    /// </summary>
    public sealed partial class PunchMatch
    {
        private readonly PunchConfig _cfg;
        private readonly PunchRandom _rng;
        private readonly PunchFighter[] _f;
        private readonly List<PunchEvent> _events = new List<PunchEvent>();
        private readonly List<int[]> _roundScores = new List<int[]>();
        private readonly List<OrderChange> _orderLog = new List<OrderChange>();

        public PunchConfig Config => _cfg;
        public IReadOnlyList<PunchFighter> Fighters => _f;
        public IReadOnlyList<PunchEvent> Events => _events;
        /// <summary>Judges' cards: one [fighter 0, fighter 1] pair per finished round.</summary>
        public IReadOnlyList<int[]> RoundScores => _roundScores;
        /// <summary>Every plan each fighter fought on, from when it took effect (the coaching report reads it).</summary>
        public IReadOnlyList<OrderChange> OrderLog => _orderLog;
        public PunchPhase Phase { get; private set; } = PunchPhase.Fighting;
        public PunchResult Result { get; private set; }
        public bool IsOver => Phase == PunchPhase.Over;
        public int Tick { get; private set; }
        /// <summary>Ticks of fighting in this round (the clock stops during a knockdown count).</summary>
        public int RoundTick { get; private set; }
        public int Round { get; private set; } = 1;
        public int RoundsTotal { get; }
        public bool Title { get; }

        /// <param name="referee">The ref (phase 10): the game picks one from the seed (PunchReferee.KindFor); checks default to a fair one.</param>
        public PunchMatch(PunchConfig cfg, int seed, PunchOrders orders0, PunchOrders orders1, bool title = false, string name0 = "Red", string name1 = "Blue",
            PunchStyle style0 = null, PunchStyle style1 = null, RefKind referee = RefKind.Fair)
        {
            _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            _rng = new PunchRandom(seed);
            _refRng = new PunchRandom(seed ^ 0x5EF1);
            Ref = new PunchReferee { Kind = referee, Name = PunchReferee.NameFor(referee, seed) };
            Title = title;
            RoundsTotal = title ? cfg.TitleRounds : cfg.Rounds;
            _f = new[] { new PunchFighter(0, name0, cfg, orders0), new PunchFighter(1, name1, cfg, orders1) };
            if (style0 != null) _f[0].Style = style0;
            if (style1 != null) _f[1].Style = style1;
            PlaceForRound();
            for (int i = 0; i < 2; i++) LogOrders(_f[i]);
        }

        /// <summary>
        /// Notes a fighter's plan as it takes effect. Set between rounds (or before the first bell), it counts from the
        /// next round's first tick; a change that replaces one made at the same moment overwrites it.
        /// </summary>
        private void LogOrders(PunchFighter f)
        {
            bool between = Phase == PunchPhase.BetweenRounds;
            var c = new OrderChange
            {
                Fighter = f.Index, Orders = f.Orders.Clone(),
                Round = between ? Round + 1 : Round, RoundTick = between ? 0 : RoundTick, Tick = between ? Tick + 1 : Tick,
            };
            for (int i = _orderLog.Count - 1; i >= 0; i--)
            {
                if (_orderLog[i].Fighter != f.Index) continue;
                if (_orderLog[i].Tick >= c.Tick) { _orderLog.RemoveAt(i); continue; }
                break;
            }
            _orderLog.Add(c);
        }

        private CVec Centre => new CVec(_cfg.RingSize * 0.5f, _cfg.RingSize * 0.5f);

        private void PlaceForRound()
        {
            _f[0].Position = Centre - new CVec(_cfg.StartDistance * 0.5f, 0f);
            _f[1].Position = Centre + new CVec(_cfg.StartDistance * 0.5f, 0f);
            PlaceRef();
        }

        // ------------------------------------------------------------ orders

        /// <summary>
        /// The corner gives new standing orders. During a round they're heard after a short beat (OrderAckSeconds) and
        /// the corner must wait OrderCooldownSeconds before the next; between rounds they apply at once.
        /// </summary>
        public bool GiveOrders(int fighter, PunchOrders orders, out string why)
        {
            why = null;
            if (Phase == PunchPhase.Over) { why = "the fight is over"; return false; }
            PunchFighter f = _f[fighter];
            // Before the first bell (the pre-fight corner) counts as between rounds: orders apply at once, no cooldown.
            if (Phase == PunchPhase.BetweenRounds || (Tick == 0 && Phase == PunchPhase.Fighting))
            {
                f.Orders = orders.Clone(); f.PendingOrders = null; f.PendingAt = -1;
                TakeComplaint(f);
                if (f.Down) RefreshGetUp(f);
                Add(PunchEventType.OrdersApplied, fighter);
                LogOrders(f);
                return true;
            }
            int cooldown = (int)MathF.Round(_cfg.OrderCooldownSeconds * _cfg.TickRate);
            if (Tick - f.LastOrderTick < cooldown)
            {
                why = $"wait {(cooldown - (Tick - f.LastOrderTick)) / (float)_cfg.TickRate:0.0} s";
                return false;
            }
            f.PendingOrders = orders.Clone();
            f.PendingAt = Tick + (int)MathF.Round(_cfg.OrderAckSeconds * _cfg.TickRate);
            f.LastOrderTick = Tick;
            Add(PunchEventType.OrdersHeard, fighter);
            return true;
        }

        /// <summary>
        /// The AI's better reading of the order just given (the keyword reading went in first, instantly): replaces it
        /// without restarting the cooldown, so the slow translation never costs the coach another 3 s. Only within the
        /// cooldown of that order, and only while fighting; between rounds GiveOrders takes anything at once anyway.
        /// </summary>
        public bool RefineOrders(int fighter, PunchOrders orders)
        {
            if (Phase != PunchPhase.Fighting) return GiveOrders(fighter, orders, out _);
            PunchFighter f = _f[fighter];
            int cooldown = (int)MathF.Round(_cfg.OrderCooldownSeconds * _cfg.TickRate);
            if (Tick - f.LastOrderTick >= cooldown) return false;
            PunchOrders next = orders.Clone();
            if (next.Complain == FoulKind.None && f.PendingOrders != null) next.Complain = f.PendingOrders.Complain; // the shout at the ref still goes in
            f.PendingOrders = next;
            // Still on its way: arrives when the first reading would have. Already in effect: takes over next tick.
            if (f.PendingAt < Tick) f.PendingAt = Tick;
            return true;
        }

        /// <summary>
        /// For a copy of a fight played elsewhere (Punch! online): a plan that took effect on the original at
        /// <paramref name="tick"/> goes in at the same moment here (call it before that tick is played, or before
        /// StartNextRound for a plan the original took at the bell). The cooldown shown is the original's.
        /// </summary>
        public void ScheduleOrders(int fighter, PunchOrders orders, int tick, int lastOrderTick)
        {
            PunchFighter f = _f[fighter];
            f.PendingOrders = orders.Clone(); f.PendingAt = tick; f.LastOrderTick = lastOrderTick;
        }

        private void ApplyPendingOrders()
        {
            foreach (PunchFighter f in _f)
            {
                if (f.PendingOrders == null || Tick < f.PendingAt) continue;
                PunchOrders next = f.PendingOrders;
                // Stunned, he may only half hear it: one change gets through (phase 9, designer: mild, never the opposite).
                if (f.Stunned && _rng.Chance(_cfg.StunMishearChance) && HalfHeard(f.Orders, next, out PunchOrders half))
                {
                    next = half;
                    f.Stats.Misheard++;
                    Add(PunchEventType.Misheard, f.Index);
                }
                f.Orders = next; f.PendingOrders = null; f.PendingAt = -1;
                TakeComplaint(f);
                if (f.Down) RefreshGetUp(f);
                Add(PunchEventType.OrdersApplied, f.Index);
                LogOrders(f);
            }
        }

        /// <summary>The old plan with only the first of the new plan's changes (the most urgent first). False if one change or none.</summary>
        public static bool HalfHeard(PunchOrders now, PunchOrders asked, out PunchOrders half)
        {
            half = now.Clone();
            half.GetUpAtCount = asked.GetUpAtCount;
            half.Complain = asked.Complain;
            int changes = (now.Focus != asked.Focus ? 1 : 0) + (now.Guard != asked.Guard ? 1 : 0) + (now.Head != asked.Head ? 1 : 0) + (now.Aggression != asked.Aggression ? 1 : 0)
                          + (now.Range != asked.Range ? 1 : 0) + (now.Target != asked.Target ? 1 : 0) + (now.Tempo != asked.Tempo ? 1 : 0)
                          + (now.Combo != asked.Combo || now.Pattern != asked.Pattern ? 1 : 0) + (now.Dirty != asked.Dirty || now.Foul != asked.Foul ? 1 : 0)
                          + (now.Showboat != asked.Showboat ? 1 : 0);
            if (changes < 2) return false;
            if (now.Focus != asked.Focus) half.Focus = asked.Focus;
            else if (now.Guard != asked.Guard) half.Guard = asked.Guard;
            else if (now.Head != asked.Head) half.Head = asked.Head;
            else if (now.Aggression != asked.Aggression) half.Aggression = asked.Aggression;
            else if (now.Range != asked.Range) half.Range = asked.Range;
            else if (now.Target != asked.Target) half.Target = asked.Target;
            else if (now.Tempo != asked.Tempo) half.Tempo = asked.Tempo;
            else if (now.Combo != asked.Combo || now.Pattern != asked.Pattern) { half.Combo = asked.Combo; half.Pattern = asked.Pattern; }
            else { half.Dirty = asked.Dirty; half.Foul = asked.Foul; }
            return true;
        }

        // ------------------------------------------------------------ the tick

        /// <summary>The house (phase 12): who it's behind, who it's booing. Part of the fight: the house behind a man gives him a small lift.</summary>
        public PunchCrowd Crowd { get; } = new PunchCrowd();

        public void Step()
        {
            if (Phase != PunchPhase.Fighting) return;
            StepFight();
            Crowd.Update(this, _cfg.Dt);
        }

        private void StepFight()
        {
            Tick++;
            ApplyPendingOrders();
            if (Phase != PunchPhase.Fighting) return; // a corner talked itself out of the fight

            if (_f[0].Down || _f[1].Down) { CountDown(); return; }
            if (Ref.TimeTicks > 0) { TimeOut(); return; } // the clock is stopped

            if (_f[0].State == FighterState.Clinch)
            {
                RoundTick++;
                // Tied up: a dirty fighter hits with the free hand, or uses his head.
                for (int i = 0; i < 2 && Phase == PunchPhase.Fighting && Ref.TimeTicks == 0 && _f[0].State == FighterState.Clinch; i++)
                {
                    PunchFighter f = _f[(Tick + i) % 2], o = _f[1 - f.Index];
                    if (WillFoul(f, FoulKind.HoldHit, _cfg.HoldHitRate * _cfg.Dt, false)) HoldHit(f, o);
                    else if (WillFoul(f, FoulKind.Headbutt, _cfg.HeadbuttClinchRate * _cfg.Dt)) Headbutt(f, o);
                }
                if (Phase != PunchPhase.Fighting || Ref.TimeTicks > 0 || _f[0].Down || _f[1].Down) return;
                foreach (PunchFighter f in _f)
                {
                    Regen(f, 1f);
                    if (f.Stunned) WearOffStun(f, _cfg.StunClinchRecovery);
                    if (--f.StateTicks <= 0) f.State = FighterState.Idle;
                }
                if (_f[0].State == FighterState.Idle)
                {
                    _f[1].State = FighterState.Idle;
                    Separate(_cfg.StartDistance * 0.6f);
                    Add(PunchEventType.RefBreak, -1);
                    LateShots(false);
                    if (Phase != PunchPhase.Fighting) return;
                }
                UpdateRef();
                EndRoundIfTime();
                return;
            }

            RoundTick++;
            int first = Tick % 2; // alternate who acts first, so neither side gets a built-in edge
            for (int k = 0; k < 2 && Phase == PunchPhase.Fighting && Ref.TimeTicks == 0; k++) Act(_f[(first + k) % 2]);
            if (Phase != PunchPhase.Fighting || _f[0].Down || _f[1].Down) return;
            if (Ref.TimeTicks == 0) HeadClash();
            if (Ref.TimeTicks > 0) { UpdateRef(); return; }

            KeepApart();
            float d = CVec.Distance(_f[0].Position, _f[1].Position);
            foreach (PunchFighter f in _f)
            {
                if (f.State != FighterState.WindUp) Regen(f, 1f);
                f.Stats.DistanceSum += d; f.Stats.DistanceSamples++;
                if (OnRopes(f)) f.Stats.TicksOnRopes++;
            }
            UpdateRef();
            EndRoundIfTime();
        }

        private void Act(PunchFighter f)
        {
            PunchFighter o = _f[1 - f.Index];
            if (f.Down || o.Down || f.State == FighterState.Clinch) return;
            if (f.Stunned) WearOffStun(f, 1);
            if (f.Burst > 0f) f.Burst = f.Burst < 0.01f ? 0f : f.Burst * MathF.Pow(0.5f, 1f / Math.Max(1, _cfg.StunBurstHalfLifeTicks));
            if (HeadOf(f) == HeadMove.Weave && f.State != FighterState.WindUp) f.Stamina = MathF.Max(0f, f.Stamina - _cfg.WeaveStaminaPerSecond * _cfg.Dt);
            if (f.Defense != Defense.None)
            {
                if (Tick > f.DefenseUntil) f.Defense = Defense.None;
                else if (f.Defense == Defense.StepBack && Tick == f.DefenseFrom)
                {
                    if (OnRopes(f)) f.Defense = Defense.Block; // backed onto the ropes since deciding: covers up instead
                    else StepBack(f, o);
                }
            }

            // Phase 12: showboating, ordered, out of range, now and then: hands down for a moment, waving him in. He's in
            // the recover state while he does it, so a shot that catches him counts as a counter.
            // Hurt, down or tied up, a combination is over.
            if (f.Stunned || f.Down || f.State == FighterState.Clinch) { f.ComboLeft = 0; f.ComboStep = 0; }
            if (f.Showboating && f.State != FighterState.Recover) f.Showboating = false;
            if (f.Orders.Showboat && f.State == FighterState.Idle && f.Defense == Defense.None && !f.Stunned && Tick >= f.NextShowboatAt
                && CVec.Distance(f.Position, o.Position) > _cfg.StartDistance * 0.55f)
            {
                f.State = FighterState.Recover; f.StateTicks = f.StateTotal = _cfg.TickRate * 5 / 6;
                f.Showboating = true; f.PunchIsCounter = false;
                f.NextShowboatAt = Tick + (int)(_cfg.TickRate * _rng.Range(5f, 9f));
                Add(PunchEventType.Showboat, f.Index);
                return;
            }

            switch (f.State)
            {
                case FighterState.Idle:
                    Move(f, o, 1f);
                    if (TryClinch(f, o)) return;
                    if (TryHeadbutt(f, o)) return;
                    TryPunch(f, o);
                    break;
                case FighterState.WindUp:
                    // Stepping into the punch.
                    f.Position = ClampToRing(f.Position + (o.Position - f.Position).Normalized * f.LungePerTick);
                    if (--f.StateTicks <= 0) Resolve(f, o);
                    break;
                case FighterState.Recover:
                    Move(f, o, 0.5f);
                    if (--f.StateTicks <= 0) f.State = FighterState.Idle;
                    break;
            }
        }

        // ------------------------------------------------------------ footwork

        public float DesiredDistance(RangePref r) => r == RangePref.Inside ? _cfg.InsideDistance : r == RangePref.Outside ? _cfg.OutsideDistance : _cfg.MidDistance;

        /// <summary>Speed and stamina factor: a tired or hurt fighter moves slower (a physical limit).</summary>
        public float Fatigue(PunchFighter f) => 0.6f + 0.4f * Clamp01(f.Stamina / _cfg.MaxStamina);

        private void Move(PunchFighter f, PunchFighter o, float factor)
        {
            CVec toward = (o.Position - f.Position);
            float dist = toward.Length;
            CVec dir = toward.Normalized;
            float speed = _cfg.WalkSpeed * Fatigue(f) * factor * (f.Stunned ? _cfg.StunMoveFactor : 1f);
            float want = DesiredDistance(f.Orders.Range);
            // A called combination has to be thrown from where its first punch reaches. Told to stay further out than
            // that (a hook to open, or a one-two to the body, from the outside), he comes in as far as it takes; otherwise
            // he would stand out of range with it on his card and never throw it.
            if (f.Orders.Combo == ComboStyle.Combos && f.Orders.PatternLength >= 2 && !f.Stunned)
            {
                PunchSpec first = PatternPunch(f, 0);
                want = Math.Min(want, first.Reach + f.Style.Reach + first.Lunge * 0.8f - _cfg.PatternStepIn);
            }
            float err = dist - want;
            float radial = Math.Clamp(err * 4f, -speed, speed);
            CVec v = dir * radial;

            float lateral;
            if (f.Orders.Focus == Focus.CircleLeft) lateral = 0.6f;
            else if (f.Orders.Focus == Focus.CircleRight) lateral = -0.6f;
            else
            {
                if (Tick >= f.DriftUntil) { f.Drift = _rng.Range(-0.35f, 0.35f); f.DriftUntil = Tick + (int)_rng.Range(40f, 90f); }
                lateral = f.Drift;
            }
            v = v + dir.Left * (speed * lateral);
            if (f.Orders.Focus == Focus.StayOffRopes && OnRopes(f)) v = v + (Centre - f.Position).Normalized * (speed * 0.8f);

            else if (Circling(f) && OnRopes(f)) v = v + (Centre - f.Position).Normalized * (speed * _cfg.CircleOffRopes);

            f.Position = ClampToRing(f.Position + v * _cfg.Dt);
            f.Moving = v.Length > 15f;
        }

        private void StepBack(PunchFighter f, PunchFighter o)
        {
            if (OnRopes(f)) return; // can't step back with the ropes behind you
            CVec away = (f.Position - o.Position).Normalized;
            f.Position = ClampToRing(f.Position + away * _cfg.StepBackDistance);
        }

        public bool OnRopes(PunchFighter f) => NearRopes(f, 0f);

        /// <summary>Within the ropes margin plus <paramref name="extra"/>.</summary>
        public bool NearRopes(PunchFighter f, float extra)
        {
            float m = _cfg.RopesMargin + extra, s = _cfg.RingSize;
            return f.Position.X < m || f.Position.Y < m || f.Position.X > s - m || f.Position.Y > s - m;
        }

        private CVec ClampToRing(CVec p)
        {
            float lo = 20f, hi = _cfg.RingSize - 20f;
            return new CVec(Math.Clamp(p.X, lo, hi), Math.Clamp(p.Y, lo, hi));
        }

        private void KeepApart()
        {
            CVec d = _f[1].Position - _f[0].Position;
            float len = d.Length;
            if (len >= _cfg.MinDistance) return;
            CVec push = d.Normalized * ((_cfg.MinDistance - len) * 0.5f);
            _f[0].Position = ClampToRing(_f[0].Position - push);
            _f[1].Position = ClampToRing(_f[1].Position + push);
        }

        private void Separate(float distance)
        {
            CVec mid = (_f[0].Position + _f[1].Position) * 0.5f;
            CVec dir = (_f[1].Position - _f[0].Position).Normalized;
            _f[0].Position = ClampToRing(mid - dir * (distance * 0.5f));
            _f[1].Position = ClampToRing(mid + dir * (distance * 0.5f));
        }

        // ------------------------------------------------------------ stamina

        /// <summary>How fast stamina comes back, 0-1: cheek and rib damage slow it (ribs heavily).</summary>
        public float RegenFactor(PunchFighter f) =>
            MathF.Max(_cfg.MinRegenFraction, 1f - _cfg.CheekRegenPenalty * (f.Cheek[0] + f.Cheek[1]) - _cfg.RibRegenPenalty * (f.Ribs[0] + f.Ribs[1]));

        private void Regen(PunchFighter f, float multiplier)
        {
            float gain = _cfg.StaminaRegen * _cfg.Dt * multiplier * (f.Moving ? _cfg.StaminaRegenMoving : 1f) * RegenFactor(f) * f.Style.Engine * (1f + _cfg.CrowdLift * Crowd.Behind(f.Index));
            float before = f.Stamina;
            f.Stamina = MathF.Min(_cfg.MaxStamina, f.Stamina + gain);
            f.Stats.StaminaRegained += f.Stamina - before;
        }

        // ------------------------------------------------------------ hits

        private void Resolve(PunchFighter a, PunchFighter d)
        {
            PunchSpec p = a.Punch;
            bool counterShot = a.PunchIsCounter, haymaker = a.PunchIsHaymaker;
            FoulKind foul = a.PunchFoul;
            a.PunchIsCounter = false; a.PunchIsHaymaker = false; a.PunchFoul = FoulKind.None;
            a.State = FighterState.Recover;
            int recover = p.RecoverTicks;
            if (a.ComboLeft > 0) recover = Math.Max(2, (int)MathF.Round(recover * _cfg.ComboRecover));          // the next one's already coming
            else if (a.ComboStep > 0) recover = (int)MathF.Round(recover * _cfg.ComboEndRecover);               // the last of a bunch: over-committed
            else if (a.Orders.Combo == ComboStyle.Singles && !counterShot) recover = Math.Max(2, (int)MathF.Round(recover * _cfg.SinglesRecover));
            a.StateTicks = a.StateTotal = recover;
            if (d.Down || d.State == FighterState.Clinch) return;

            float dist = CVec.Distance(a.Position, d.Position);
            bool active = d.Defense != Defense.None && Tick >= d.DefenseFrom;
            if (dist > p.Reach + a.Style.Reach + 5f)
            {
                a.Stats.Whiffed++;
                if (active && d.Defense == Defense.StepBack)
                {
                    d.Stats.SteppedBack++; Add(PunchEventType.SteppedBack, d.Index, p.Type);
                    if (_rng.Chance(_cfg.StepBackCounterChance)) OpenCounter(d, CounterOpening.StepBack, p.Type);
                }
                else Add(PunchEventType.Whiffed, a.Index, p.Type);
                return;
            }

            Side side = a.PunchSide;
            int s = (int)side;
            bool head = p.Zone == Zone.Head;
            if (head) d.Stats.HeadPunchesAt[s]++;
            float uppercutBonus = 1f;

            if (active)
            {
                switch (d.Defense)
                {
                    case Defense.Slip when head:
                        if (_rng.Chance(p.Straight ? _cfg.SlipVsStraight : _cfg.SlipVsHook))
                        {
                            d.Stats.Slipped++; d.Stats.HeadPunchesStopped[s]++; a.Stats.Whiffed++;
                            OpenCounter(d, CounterOpening.Slip, p.Type);
                            Add(PunchEventType.Slipped, d.Index, p.Type);
                            return;
                        }
                        break;
                    case Defense.Duck when head:
                        if (p.Type == PunchType.Uppercut) { uppercutBonus = _cfg.UppercutVsDuck; break; }
                        // He ducked: a dirty fighter brings the hook down on the back of his head.
                        if (!p.Straight && WillFoul(a, FoulKind.Rabbit, _cfg.RabbitChance)) { foul = FoulKind.Rabbit; uppercutBonus = _cfg.RabbitDamage; break; }
                        if (_rng.Chance(p.Straight ? _cfg.DuckVsStraight : _cfg.DuckVsHook))
                        {
                            d.Stats.Ducked++; d.Stats.HeadPunchesStopped[s]++; a.Stats.Whiffed++;
                            OpenCounter(d, CounterOpening.Duck, p.Type);
                            Add(PunchEventType.Ducked, d.Index, p.Type);
                            return;
                        }
                        break;
                    case Defense.Block:
                        bool wrongHeight = (head && d.Orders.Guard == Guard.Low) || (!head && d.Orders.Guard == Guard.High);
                        float stop = _cfg.ActiveBlockChance * (wrongHeight ? 0.7f : 1f) * (haymaker ? _cfg.HaymakerBlockFactor : 1f)
                                     * (d.Orders.Focus == Focus.Parry ? _cfg.ParryFocusBlockFactor : 1f);
                        if (_rng.Chance(stop))
                        {
                            if (!wrongHeight && !d.Stunned && _rng.Chance(ParryChance(d, side))) { if (haymaker) a.Stats.HaymakersBlocked++; Parry(a, d, p, side); return; }
                            if (haymaker) a.Stats.HaymakersBlocked++;
                            Block(a, d, p, side, haymaker);
                            return;
                        }
                        break;
                }
            }
            else
            {
                // Weaving: the head isn't where the punch was aimed, reaction or not. Hooks roll over the top; uppercuts find it.
                // A dirty fighter brings a hook down behind the bobbing head instead.
                if (head && !p.Straight && p.Type != PunchType.Uppercut && HeadOf(d) == HeadMove.Weave && d.State != FighterState.WindUp
                    && WillFoul(a, FoulKind.Rabbit, _cfg.RabbitChance))
                {
                    foul = FoulKind.Rabbit; uppercutBonus = _cfg.RabbitDamage;
                }
                else if (head && p.Type != PunchType.Uppercut && HeadOf(d) == HeadMove.Weave && d.State != FighterState.WindUp
                    && _rng.Chance((p.Straight ? _cfg.WeaveVsStraight : _cfg.WeaveVsHook) * Fatigue(d)))
                {
                    d.Stats.Weaved++; d.Stats.HeadPunchesStopped[s]++; a.Stats.Whiffed++;
                    OpenCounter(d, CounterOpening.Weave, p.Type);
                    Add(PunchEventType.Weaved, d.Index, p.Type);
                    return;
                }
                // Behind the head, the guard isn't there; below the belt, it's half there.
                if (foul != FoulKind.Rabbit && _rng.Chance(PassiveBlockChance(d, head, side) * (haymaker ? _cfg.HaymakerPassiveBlockFactor : 1f) * (foul == FoulKind.LowBlow ? 0.5f : 1f))) { if (haymaker) a.Stats.HaymakersBlocked++; Block(a, d, p, side, haymaker); return; }
            }
            if (HeadOf(d) == HeadMove.Weave) uppercutBonus *= p.Type == PunchType.Uppercut ? _cfg.WeaveUppercutBonus : !head ? _cfg.WeaveBodyBonus : 1f;

            // It lands.
            float dmg = p.Damage * _cfg.DamageScale * a.PunchDamageMultiplier * uppercutBonus / d.Style.Chin;
            if (foul == FoulKind.LowBlow) dmg *= _cfg.LowBlowDamage;
            bool counter = d.State == FighterState.WindUp || d.State == FighterState.Recover;
            if (counter)
            {
                dmg *= _cfg.CounterMultiplier;
                a.Stats.Countered++;
                Add(PunchEventType.Countered, a.Index, p.Type, dmg);
                if (d.State == FighterState.WindUp)
                {
                    // Caught mid-punch: the punch is lost.
                    d.State = FighterState.Recover; d.StateTicks = d.StateTotal = 8; d.PunchIsCounter = false; d.ComboLeft = 0; d.ComboStep = 0;
                    Add(PunchEventType.Interrupted, d.Index, d.Punch.Type);
                }
            }
            bool bodyKnockdown = false;
            if (head)
            {
                dmg *= 1f + _cfg.CheekDamageBonus * d.Cheek[s];
                d.Health -= dmg;
                d.Cheek[s] = MathF.Min(1f, d.Cheek[s] + dmg * _cfg.CheekDamagePerHit);
                d.Eye[s] = MathF.Min(1f, d.Eye[s] + dmg * _cfg.EyeDamagePerHit * (1f + _cfg.CutEyeFactor * d.Cut[s]));
                GrowCut(d, side, dmg);
                a.Stats.DamageDealtHead += dmg; d.Stats.HeadTaken += dmg; d.Stats.CheekTaken[s] += dmg;
            }
            else
            {
                float drain = dmg * _cfg.BodyStaminaDrain * (foul == FoulKind.LowBlow ? _cfg.LowBlowStamina : 1f);
                d.Ribs[s] = MathF.Min(1f, d.Ribs[s] + dmg * _cfg.RibDamagePerHit);
                bodyKnockdown = d.Stamina - drain < _cfg.BodyKnockdownStamina && d.Ribs[s] >= _cfg.BodyKnockdownRibs && _rng.Chance(_cfg.BodyKnockdownChance);
                d.Stats.StaminaDrainedByBody += MathF.Min(drain, d.Stamina);
                d.Stamina = MathF.Max(0f, d.Stamina - drain);
                d.Health -= dmg * _cfg.BodyHealthFraction;
                a.Stats.DamageDealtBody += dmg; d.Stats.BodyTaken += dmg; d.Stats.RibsTaken[s] += dmg;
            }
            a.Stats.Landed++;
            if (counterShot) { a.Stats.CounterShotsLanded++; d.Countered[(int)a.CounterAgainst] += 1f; d.Stats.CounteredOff[(int)a.CounterAgainst]++; }
            if (haymaker) { a.Stats.HaymakersLanded++; Add(PunchEventType.HaymakerLanded, a.Index, p.Type, dmg, side); }
            a.RoundDamageDealt += dmg;
            Add(PunchEventType.Landed, a.Index, p.Type, dmg, side);
            a.StunShots = 0; // answered

            // A foul: the ref sees it (time out, no knockdown counted) or he doesn't.
            if (foul != FoulKind.None)
            {
                bool seen = CommitFoul(a, foul, side);
                if (Phase != PunchPhase.Fighting) return;
                if (seen) { if (d.Health < 1f) d.Health = 1f; return; }
            }
            if (d.Health <= 0f || bodyKnockdown) { Knockdown(d, a, bodyKnockdown && d.Health > 0f); return; }
            if (RefStops(d, a)) return;
            if (foul == FoulKind.LowBlow && !d.Stunned && Tick >= d.StunImmuneUntil && _refRng.Chance(_cfg.LowBlowDoubleOver)) { Stun(d, a, 0.25f); return; } // doubled over
            if (!head) return;

            // Stunned already: a clean head shot can put him down with health left. Otherwise, a big one stuns.
            if (d.Stunned || Tick < d.StunImmuneUntil)
            {
                if (!d.Stunned) return;
                if (_rng.Chance(_cfg.StunKnockdownChance * Clamp01(dmg / _cfg.StunKnockdownDamage))) Knockdown(d, a, false);
                return;
            }
            d.Burst += dmg;
            float scale = (1f - _cfg.StunHurtFactor * (1f - Clamp01(d.Health / _cfg.MaxHealth))) * (1f - _cfg.StunEasier * Math.Min(d.Stats.StunsTaken, 2));
            // The bigger the shot, the likelier (squared: a big puncher stuns more, but not out of all proportion).
            float size = dmg / (_cfg.StunDamage * scale);
            if (_rng.Chance(size * size) || d.Burst >= _cfg.StunBurst * scale) Stun(d, a, size);
        }

        /// <summary>The perfect block: when it lands depends on reaction (gas, eyes) and the style's timing; the parry focus makes it likelier.</summary>
        public float ParryChance(PunchFighter d, Side side) =>
            Clamp01(_cfg.ParryChance * (d.Orders.Focus == Focus.Parry ? 1f + _cfg.ParryFocusBonus : 1f) * (0.4f + 0.6f * Clamp01(d.Stamina / _cfg.MaxStamina))
                    * (1f - d.Eye[(int)side]) + d.Style.Timing);

        private void Parry(PunchFighter a, PunchFighter d, PunchSpec p, Side side)
        {
            a.StateTicks += _cfg.ParryRecoverTicks; a.StateTotal += _cfg.ParryRecoverTicks; // the glove knocked off line
            a.Stats.BlockedByOpponent++; d.Stats.Blocked++; d.Stats.Parried++;
            if (p.Zone == Zone.Head) d.Stats.HeadPunchesStopped[(int)side]++;
            OpenCounter(d, CounterOpening.Parry, p.Type);
            Add(PunchEventType.Parried, d.Index, p.Type, 0f, side);
        }

        private void OpenCounter(PunchFighter d, CounterOpening how, PunchType against)
        {
            d.CounterReadyUntil = Tick + _cfg.CounterWindowTicks;
            d.CounterOff = how; d.CounterAgainst = against;
        }

        private void Stun(PunchFighter d, PunchFighter a, float over)
        {
            float seconds = _cfg.StunSecondsMin + (_cfg.StunSecondsMax - _cfg.StunSecondsMin) * Clamp01(over * 4f - 0.5f);
            d.StunTicks = d.StunTotal = Math.Max(1, (int)MathF.Round(seconds * _cfg.TickRate));
            d.Burst = 0f; d.Defense = Defense.None; d.CounterReadyUntil = -1;
            d.Stats.StunsTaken++; a.Stats.StunsCaused++;
            Add(PunchEventType.Stunned, d.Index, default, seconds);
        }

        private void WearOffStun(PunchFighter f, int ticks)
        {
            f.StunTicks = Math.Max(0, f.StunTicks - ticks);
            if (f.StunTicks > 0) return;
            f.StunShots = 0;
            f.StunImmuneUntil = Tick + (int)MathF.Round(_cfg.StunCooldownSeconds * _cfg.TickRate);
            f.Burst = 0f;
            Add(PunchEventType.StunCleared, f.Index);
        }

        /// <summary>The chance a fighter's guard stops a punch it didn't react to.</summary>
        public float PassiveBlockChance(PunchFighter d, bool head, Side side)
        {
            float c;
            if (head) c = d.Orders.Guard == Guard.High ? 0.5f : d.Orders.Guard == Guard.Normal ? 0.35f : 0.1f;
            else c = d.Orders.Guard == Guard.Low ? 0.5f : d.Orders.Guard == Guard.Normal ? 0.35f : 0.1f;
            if (head && d.Orders.Focus == Focus.ProtectLeft) c += side == Side.Left ? 0.3f : -0.1f;
            if (head && d.Orders.Focus == Focus.ProtectRight) c += side == Side.Right ? 0.3f : -0.1f;
            if (head) c *= 1f - 0.3f * d.Eye[(int)side]; // a closed eye can't place the glove either
            if (d.Orders.Head == HeadMove.Still) c += _cfg.StillBlockBonus;
            if (d.Stunned) c *= _cfg.StunPassiveBlock;
            return Clamp01(c);
        }

        private void Block(PunchFighter a, PunchFighter d, PunchSpec p, Side side, bool haymaker = false)
        {
            float chip = p.Damage * _cfg.DamageScale * a.PunchDamageMultiplier * _cfg.BlockChip / d.Style.Chin * (haymaker ? _cfg.HaymakerChip : 1f);
            if (p.Zone == Zone.Head) { d.Health -= chip; d.Stats.HeadPunchesStopped[(int)side]++; }
            else d.Stamina = MathF.Max(0f, d.Stamina - chip * _cfg.BodyStaminaDrain);
            d.Stamina = MathF.Max(0f, d.Stamina - _cfg.BlockStaminaCost);
            a.Stats.BlockedByOpponent++; d.Stats.Blocked++;
            Add(PunchEventType.Blocked, d.Index, p.Type, chip, side);
            if (d.Health <= 0f) Knockdown(d, a, false);
        }

        // ------------------------------------------------------------ knockdowns

        private void Knockdown(PunchFighter d, PunchFighter a, bool body)
        {
            d.State = FighterState.Down; d.Defense = Defense.None; d.Count = 0; d.CountTicks = 0; d.StunTicks = 0; d.Burst = 0f; d.StunShots = 0;
            d.KnockdownsThisRound++; d.Stats.Knockdowns++;
            if (body) d.Stats.BodyKnockdowns++;
            a.State = FighterState.Idle; a.Defense = Defense.None; a.PunchIsCounter = false;
            Add(PunchEventType.Knockdown, d.Index, default, body ? 1f : 0f);
            if (d.KnockdownsThisRound >= _cfg.KnockdownsForTko)
            {
                Add(PunchEventType.TechnicalKnockOut, d.Index);
                End(a.Index, FightEnding.TechnicalKnockOut, $"{a.Name} wins by TKO in round {Round} ({_cfg.KnockdownsForTko} knockdowns)");
                return;
            }
            // How long the body needs, decided now (seeded). The corner's "stay down till N" can only make it longer.
            float need = 2f + _cfg.CountPerKnockdown * (d.Stats.Knockdowns - 1) + 5f * (1f - Clamp01(d.Stamina / _cfg.MaxStamina)) + _rng.Range(0f, 2.5f) + MathF.Max(0f, -d.Health) / 3f;
            d.RequiredCount = need >= 10f ? 10 : (int)MathF.Ceiling(need);
            RefreshGetUp(d);
        }

        private void RefreshGetUp(PunchFighter d) =>
            d.UpAtCount = d.RequiredCount >= 10 ? 10 : Math.Max(d.RequiredCount, Math.Min(d.Orders.GetUpAtCount, 9));

        private void CountDown()
        {
            PunchFighter d = _f[0].Down ? _f[0] : _f[1];
            PunchFighter a = _f[1 - d.Index];
            Regen(d, 2f); // resting on the canvas
            Regen(a, 1f);
            if (++d.CountTicks < _cfg.TicksPerCount) return;
            d.CountTicks = 0;
            d.Count++;
            if (d.Count >= 10)
            {
                Add(PunchEventType.KnockOut, d.Index, default, 10f);
                End(a.Index, FightEnding.KnockOut, $"{a.Name} wins by KO in round {Round}");
                return;
            }
            if (d.Count >= d.UpAtCount)
            {
                d.State = FighterState.Idle;
                d.Health = MathF.Max(MathF.Max(d.Health, _cfg.GetUpHealth + _cfg.GetUpHealthPerStamina * d.Stamina - _cfg.GetUpHealthPerKnockdown * d.Stats.Knockdowns), 12f);
                Add(PunchEventType.GetUp, d.Index, default, d.Count);
                Separate(_cfg.StartDistance);
            }
        }

        // ------------------------------------------------------------ rounds

        private void EndRoundIfTime()
        {
            if (Phase != PunchPhase.Fighting || RoundTick < _cfg.RoundTicks) return;
            Add(PunchEventType.RoundEnd, -1, default, Round);
            LateShots(true); // after the bell
            if (Phase != PunchPhase.Fighting) return;
            _roundScores.Add(ScoreRound());
            if (Round >= RoundsTotal)
            {
                int p0 = 0, p1 = 0;
                foreach (int[] c in _roundScores) { p0 += c[0]; p1 += c[1]; }
                if (p0 == p1)
                {
                    // Level on the cards: the judges lean to whoever clearly did more over the fight.
                    float t0 = _f[0].Stats.DamageDealtHead + _f[0].Stats.DamageDealtBody, t1 = _f[1].Stats.DamageDealtHead + _f[1].Stats.DamageDealtBody;
                    if (MathF.Abs(t0 - t1) >= _cfg.DrawMargin) { int w = t0 > t1 ? 0 : 1; End(w, FightEnding.Decision, $"{_f[w].Name} wins a split decision, level {p0}-{p1} but the busier, harder work"); }
                    else End(-1, FightEnding.Draw, $"draw on points, {p0}-{p1}");
                }
                else End(p0 > p1 ? 0 : 1, FightEnding.Decision, $"{_f[p0 > p1 ? 0 : 1].Name} wins on points, {Math.Max(p0, p1)}-{Math.Min(p0, p1)}");
                return;
            }
            Phase = PunchPhase.BetweenRounds;
            foreach (PunchFighter f in _f) if (Doctor(f)) return; // the doctor looks in the corner
        }

        /// <summary>The round on the cards as it stands: 10-9 to the one who did more, a point per knockdown and per foul point off.</summary>
        private int[] ScoreRound()
        {
            float d0 = _f[0].RoundDamageDealt, d1 = _f[1].RoundDamageDealt;
            var card = new[] { 10, 10 };
            if (MathF.Abs(d0 - d1) >= _cfg.EvenRoundMargin) card[d0 > d1 ? 1 : 0] = 9;
            for (int i = 0; i < 2; i++) card[i] -= _f[i].KnockdownsThisRound + _f[i].PointsOffThisRound;
            return card;
        }

        /// <summary>After the break: the fighters recover a little and the next round starts.</summary>
        public void StartNextRound()
        {
            if (Phase != PunchPhase.BetweenRounds) return;
            Round++;
            RoundTick = 0;
            Crowd.NewRound();
            foreach (PunchFighter f in _f)
            {
                f.Stamina = MathF.Min(_cfg.MaxStamina, f.Stamina + _cfg.RestStamina);
                f.Health = MathF.Min(_cfg.MaxHealth, f.Health + _cfg.RestHealth);
                for (int s = 0; s < 2; s++)
                {
                    f.Eye[s] = MathF.Max(0f, f.Eye[s] - _cfg.RestInjury);
                    f.Cheek[s] = MathF.Max(0f, f.Cheek[s] - _cfg.RestInjury);
                    f.Ribs[s] = MathF.Max(0f, f.Ribs[s] - _cfg.RestInjury);
                }
                f.KnockdownsThisRound = 0; f.RoundDamageDealt = 0f;
                f.State = FighterState.Idle; f.Defense = Defense.None; f.CounterReadyUntil = -1; f.PunchIsCounter = false; f.PunchIsHaymaker = false;
                f.StunTicks = 0; f.Burst = 0f; f.HaymakerReadyAt = 0; f.StunImmuneUntil = 0; // saved by the bell
                f.ComboLeft = 0; f.ComboStep = 0;
                f.PunchFoul = FoulKind.None; f.NextFoulAt = 0; f.PointsOffThisRound = 0; f.ClinchesThisRound = 0; f.StunShots = 0;
                for (int s = 0; s < 2; s++)
                {
                    f.Cut[s] = MathF.Max(0f, f.Cut[s] - _cfg.RestCut); // the cutman
                    if (f.Cut[s] <= 0f) f.CutCause[s] = 0;
                }
                Ref.Watch[f.Index] = 1f + (Ref.Watch[f.Index] - 1f) * 0.5f;
                Ref.Annoyed[f.Index] = MathF.Max(0f, Ref.Annoyed[f.Index] - 0.5f);
                for (int i = 0; i < f.Countered.Length; i++) f.Countered[i] *= 0.5f;
                if (f.PendingOrders != null) { f.Orders = f.PendingOrders; f.PendingOrders = null; f.PendingAt = -1; }
                f.LastOrderTick = int.MinValue / 2;
            }
            Ref.TimeTicks = 0; Ref.TimeFor = -1; Ref.DoctorAfter = false;
            PlaceForRound();
            Phase = PunchPhase.Fighting;
        }

        /// <summary>Runs the fight to its end. <paramref name="betweenRounds"/> is called in each break (to give orders).</summary>
        public PunchResult RunToEnd(Action<PunchMatch> betweenRounds = null, Action<PunchMatch> everyTick = null)
        {
            while (!IsOver)
            {
                if (Phase == PunchPhase.Fighting) { Step(); everyTick?.Invoke(this); }
                else { betweenRounds?.Invoke(this); StartNextRound(); }
            }
            return Result;
        }

        private void End(int winner, FightEnding ending, string reason)
        {
            int p0 = 0, p1 = 0;
            foreach (int[] c in _roundScores) { p0 += c[0]; p1 += c[1]; }
            Result = new PunchResult { Winner = winner, Ending = ending, Round = Round, Points = new[] { p0, p1 }, Reason = reason };
            Phase = PunchPhase.Over;
            Add(PunchEventType.FightEnd, winner);
            Crowd.Update(this, 0f); // the verdict: a robbery turns the house
        }

        private void Add(PunchEventType type, int fighter, PunchType punch = default, float value = 0f, Side side = Side.Left) =>
            _events.Add(new PunchEvent { Tick = Tick, Round = Round, Type = type, Fighter = fighter, Punch = punch, Value = value, Side = side });

        private static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

        /// <summary>A hash of the whole fight state, for replay and determinism checks.</summary>
        public ulong StateHash()
        {
            ulong h = 14695981039346656037UL;
            void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
            void MixF(float v) => Mix((ulong)BitConverter.SingleToInt32Bits(v));
            Mix((ulong)Tick); Mix((ulong)RoundTick); Mix((ulong)Round); Mix(_rng.State); Mix(_refRng.State);
            MixF(Ref.Position.X); MixF(Ref.Position.Y); Mix((ulong)Ref.TimeTicks);
            foreach (PunchFighter f in _f)
            {
                MixF(f.Position.X); MixF(f.Position.Y); MixF(f.Health); MixF(f.Stamina);
                for (int s = 0; s < 2; s++) { MixF(f.Eye[s]); MixF(f.Cheek[s]); MixF(f.Ribs[s]); }
                Mix((ulong)f.State); Mix((ulong)f.StateTicks); Mix((ulong)f.StunTicks);
            }
            return h;
        }
    }
}
