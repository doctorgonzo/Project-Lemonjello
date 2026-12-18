using System;

namespace Coachbots.Punch
{
    /// <summary>
    /// The referee (phase 10, designer 2026-12-17): a figure in the ring who works to keep both fighters in view, so a
    /// foul on his blind side or buried in a clinch can be missed. He hears the corners: a right complaint makes him watch
    /// that fighter closer, a wrong one tries his patience.
    /// </summary>
    public sealed class PunchReferee
    {
        public RefKind Kind;
        public string Name;
        public CVec Position;
        /// <summary>Which side of the fighters' line he works (+1 or -1).</summary>
        public float SideSign = 1f;
        /// <summary>How closely he watches each fighter: 1 normally, up to 2.</summary>
        public readonly float[] Watch = { 1f, 1f };
        /// <summary>How fed up he is with each corner's complaints, and whether he's warned it.</summary>
        public readonly float[] Annoyed = new float[2];
        public readonly bool[] CornerWarned = new bool[2];
        /// <summary>Time out: ticks left (the clock is stopped), who it's for (-1: nobody), and whether the doctor looks at the end.</summary>
        public int TimeTicks;
        public int TimeFor = -1;
        public bool DoctorAfter;
        /// <summary>He doesn't stand perfectly square: the angle he's drifted to (radians off square-on), rethought now and then.</summary>
        public float Offset;
        public int NextThink;

        private static readonly string[] FairNames = { "DELL MORROW", "GRETA HOLM", "AMOS REDD" };
        private static readonly string[] StrictNames = { "ANSEL PIKE", "NURIA SOL", "WALT KEENE" };
        private static readonly string[] LenientNames = { "IKE BRANNIGAN", "TOMMY VALE", "LOU FARRAGO" };

        /// <summary>The ref a fight gets from its seed (the view, the server and every copy agree).</summary>
        public static RefKind KindFor(int seed)
        {
            uint h = (uint)seed * 2654435761u;
            h ^= h >> 15;
            return (RefKind)(h % 3u);
        }

        public static string NameFor(RefKind kind, int seed)
        {
            string[] names = kind == RefKind.Strict ? StrictNames : kind == RefKind.LetsThemFight ? LenientNames : FairNames;
            uint h = (uint)seed * 2246822519u;
            h ^= h >> 13;
            return names[h % (uint)names.Length];
        }

        public static string Describe(RefKind kind) => kind switch
        {
            RefKind.Strict => "STRICT: SEES A LOT, BREAKS FAST, STOPS IT EARLY",
            RefKind.LetsThemFight => "LETS THEM FIGHT: MISSES THINGS, HATES WHINING",
            _ => "FAIR: CALLS IT DOWN THE MIDDLE",
        };
    }

    public sealed partial class PunchMatch
    {
        private readonly PunchRandom _refRng;
        public PunchReferee Ref { get; }

        // ------------------------------------------------------------ the ref's numbers

        private float RefEyes => Ref.Kind == RefKind.Strict ? _cfg.RefEyesStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.RefEyesLenient : _cfg.RefEyesFair;
        public int WarningsAllowed => Ref.Kind == RefKind.Strict ? _cfg.WarningsStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.WarningsLenient : _cfg.WarningsFair;
        public int DqPoints => Ref.Kind == RefKind.Strict ? _cfg.DqPointsStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.DqPointsLenient : _cfg.DqPointsFair;
        private int HoldingLimit => Ref.Kind == RefKind.Strict ? _cfg.HoldingStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.HoldingLenient : _cfg.HoldingFair;
        private int StopShots => Ref.Kind == RefKind.Strict ? _cfg.StopStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.StopLenient : _cfg.StopFair;
        private int ClinchLength => Math.Max(10, (int)MathF.Round(_cfg.ClinchTicks * (Ref.Kind == RefKind.Strict ? _cfg.ClinchStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.ClinchLenient : 1f)));

        private float SeeBase(FoulKind k) => k switch
        {
            FoulKind.LowBlow => _cfg.SeeLowBlow, FoulKind.Headbutt => _cfg.SeeHeadbutt, FoulKind.Rabbit => _cfg.SeeRabbit,
            FoulKind.HoldHit => _cfg.SeeHoldHit, FoulKind.Late => _cfg.SeeLate, _ => 1f,
        };

        /// <summary>
        /// How well the ref can see a foul by this fighter, 0-1: from the side he sees between them; from behind one of
        /// them, the bodies are in the way (heads less so). Further off, worse; tangled in a clinch, worse; watching
        /// this fighter closely, better.
        /// </summary>
        public float RefView(int fouler, FoulKind kind)
        {
            if (kind == FoulKind.Late || kind == FoulKind.Holding) return Clamp01(RefEyes * Ref.Watch[fouler]);
            CVec a = _f[0].Position, b = _f[1].Position, mid = (a + b) * 0.5f;
            CVec axis = (b - a).Normalized, to = Ref.Position - mid;
            CVec tn = to.Normalized;
            float side = MathF.Abs(axis.X * tn.Y - axis.Y * tn.X);
            float view = kind == FoulKind.Headbutt ? 0.25f + 0.75f * side : 0.15f + 0.85f * side;
            view *= Math.Clamp(1.3f - to.Length / 400f, 0.5f, 1f);
            if (_f[0].State == FighterState.Clinch && kind != FoulKind.Rabbit) view *= 0.75f;
            return Clamp01(view * RefEyes * Ref.Watch[fouler]);
        }

        // ------------------------------------------------------------ the fighters' side

        /// <summary>How dirty it fights: its orders, its nature, or desperation, unless one more point means a DQ (then only its corner can make it).</summary>
        public DirtyLevel DirtyOf(PunchFighter f)
        {
            DirtyLevel d = f.Orders.Dirty;
            // One more point and he's out: even told to fight dirty, he only fouls where the ref can't see.
            if (f.Stats.PointsDeducted >= DqPoints - 1) return d == DirtyLevel.Dirty ? DirtyLevel.Sneaky : d;
            if (f.Style.Dirty > d) d = f.Style.Dirty;
            if (d == DirtyLevel.Clean && Desperate(f)) d = DirtyLevel.Sneaky;
            return d;
        }

        /// <summary>Losing badly: hurt, and behind on the cards or been down.</summary>
        public bool Desperate(PunchFighter f)
        {
            if (f.Health >= _cfg.DesperateHealth * _cfg.MaxHealth) return false;
            if (f.Stats.Knockdowns > 0) return true;
            int mine = 0, theirs = 0;
            foreach (int[] c in _roundScores) { mine += c[f.Index]; theirs += c[1 - f.Index]; }
            return mine < theirs || f.RoundDamageDealt + 3f < _f[1 - f.Index].RoundDamageDealt;
        }

        /// <summary>How keen it is on this foul now (0: it won't).</summary>
        private float FoulAppetite(PunchFighter f, FoulKind kind)
        {
            DirtyLevel lvl = DirtyOf(f);
            if (lvl == DirtyLevel.Clean) return 0f;
            float m = lvl == DirtyLevel.Dirty ? 1.3f : 1f;
            bool ordered = f.Orders.Dirty != DirtyLevel.Clean;
            if (!ordered && f.Style.Dirty == DirtyLevel.Clean) m *= _cfg.DesperateFouls;
            FoulKind pref = ordered ? f.Orders.Foul : f.Style.Foul;
            if (pref != FoulKind.Any && pref != FoulKind.None) m *= pref == kind ? 1.6f : _cfg.OtherFoulsFactor;
            return m;
        }

        /// <summary>True when it goes for this foul now (a sneaky fighter checks the ref first). Draws from the ref's dice, not the fight's.</summary>
        private bool WillFoul(PunchFighter f, FoulKind kind, float chance, bool cooldown = true)
        {
            if (cooldown && Tick < f.NextFoulAt) return false;
            float a = FoulAppetite(f, kind);
            if (a <= 0f) return false;
            if (DirtyOf(f) == DirtyLevel.Sneaky && RefView(f.Index, kind) >= _cfg.SneakyView) return false;
            return _refRng.Chance(Clamp01(chance * a));
        }

        /// <summary>A foul done: logged, and the ref sees it or doesn't. Returns whether he saw it.</summary>
        private bool CommitFoul(PunchFighter f, FoulKind kind, Side side, bool blatant = false)
        {
            f.Stats.FoulsThrown[(int)kind]++;
            f.LastFoulTick[(int)kind] = Tick;
            f.NextFoulAt = Tick + (int)MathF.Round(_cfg.FoulCooldownSeconds * _cfg.TickRate);
            Add(PunchEventType.Foul, f.Index, default, (float)kind, side);
            if (!_refRng.Chance(MathF.Min(0.97f, SeeBase(kind) * RefView(f.Index, kind)))) return false;
            CallFoul(f, kind, blatant);
            return true;
        }

        /// <summary>The ref saw it: a warning, then points off, then a DQ. A low blow, headbutt or rabbit punch gets the fouled man a breather.</summary>
        private void CallFoul(PunchFighter f, FoulKind kind, bool blatant)
        {
            f.Stats.FoulsSeen[(int)kind]++;
            Add(PunchEventType.FoulSeen, f.Index, default, (float)kind);
            Ref.Watch[f.Index] = MathF.Min(2f, Ref.Watch[f.Index] + 0.25f);
            if (blatant || f.Stats.Warnings >= WarningsAllowed) Deduct(f, kind);
            else { f.Stats.Warnings++; Add(PunchEventType.Warning, f.Index, default, (float)kind); }
            if (Phase != PunchPhase.Fighting) return;
            float secs = kind == FoulKind.LowBlow ? _cfg.TimeLowBlow : kind == FoulKind.Headbutt ? _cfg.TimeHeadbutt : kind == FoulKind.Rabbit ? _cfg.TimeRabbit : 0f;
            if (secs > 0f) CallTime(1 - f.Index, secs);
        }

        private void Deduct(PunchFighter f, FoulKind kind)
        {
            f.PointsOffThisRound++; f.Stats.PointsDeducted++;
            Add(PunchEventType.PointDeducted, f.Index, default, (float)kind);
            if (f.Stats.PointsDeducted < DqPoints || Phase == PunchPhase.Over) return;
            PunchFighter o = _f[1 - f.Index];
            Add(PunchEventType.Disqualified, f.Index);
            End(o.Index, FightEnding.Disqualification, $"{o.Name} wins by disqualification in round {Round} ({f.Name} fouled out)");
        }

        /// <summary>Time out: the clock stops, the fighters stand off, the fouled man gets his breath.</summary>
        private void CallTime(int forFighter, float seconds, bool doctor = false)
        {
            if (Phase != PunchPhase.Fighting || _f[0].Down || _f[1].Down) return;
            Ref.TimeTicks = Math.Max(Ref.TimeTicks, (int)MathF.Round(seconds * _cfg.TickRate));
            Ref.TimeFor = forFighter;
            Ref.DoctorAfter |= doctor;
            foreach (PunchFighter f in _f)
            {
                f.State = FighterState.Idle; f.StateTicks = 0; f.Defense = Defense.None;
                f.PunchIsCounter = false; f.PunchIsHaymaker = false; f.PunchFoul = FoulKind.None; f.CounterReadyUntil = -1;
            }
            if (forFighter >= 0) _f[forFighter].Stats.TimeOuts++;
            Add(PunchEventType.RefTime, forFighter, default, seconds);
        }

        private void TimeOut()
        {
            foreach (PunchFighter f in _f)
            {
                Regen(f, f.Index == Ref.TimeFor ? 3f : 1f);
                if (f.Stunned) WearOffStun(f, f.Index == Ref.TimeFor ? 3 : 1);
            }
            UpdateRef();
            if (--Ref.TimeTicks > 0) return;
            Ref.TimeFor = -1;
            Separate(_cfg.StartDistance * 0.6f);
            Add(PunchEventType.RefResume, -1);
            bool doctor = Ref.DoctorAfter;
            Ref.DoctorAfter = false;
            foreach (PunchFighter f in _f) if ((doctor || f.Cut[0] >= _cfg.DoctorCut || f.Cut[1] >= _cfg.DoctorCut) && Doctor(f)) return;
        }

        // ------------------------------------------------------------ the fouls

        /// <summary>Damage from a foul (not a punch): head or body, like a landed shot.</summary>
        private void FoulDamage(PunchFighter a, PunchFighter d, float dmg, bool head, Side side)
        {
            int s = (int)side;
            if (head)
            {
                d.Health -= dmg;
                d.Cheek[s] = MathF.Min(1f, d.Cheek[s] + dmg * _cfg.CheekDamagePerHit);
                d.Eye[s] = MathF.Min(1f, d.Eye[s] + dmg * _cfg.EyeDamagePerHit * (1f + _cfg.CutEyeFactor * d.Cut[s]));
                GrowCut(d, side, dmg);
                a.Stats.DamageDealtHead += dmg; d.Stats.HeadTaken += dmg;
            }
            else
            {
                float drain = dmg * _cfg.BodyStaminaDrain;
                d.Stamina = MathF.Max(0f, d.Stamina - drain);
                d.Health -= dmg * _cfg.BodyHealthFraction;
                a.Stats.DamageDealtBody += dmg; d.Stats.BodyTaken += dmg;
            }
            a.RoundDamageDealt += dmg;
        }

        /// <summary>A headbutt, in close or in the clinch: damage, a cut, maybe a stun. Unseen, the ref still sees the blood (an "accidental" clash).</summary>
        private void Headbutt(PunchFighter a, PunchFighter d)
        {
            Side side = _refRng.Chance(0.5f) ? Side.Left : Side.Right;
            float dmg = _cfg.HeadbuttDamage * a.Style.Power / d.Style.Chin;
            FoulDamage(a, d, dmg, true, side);
            bool opened = OpenCut(d, side, d.Cut[(int)side] > 0f ? _cfg.HeadbuttCut / 3f : _cfg.HeadbuttCut, 2);
            bool seen = CommitFoul(a, FoulKind.Headbutt, side);
            if (Phase != PunchPhase.Fighting) return;
            if (seen) { if (opened) d.CutCause[(int)side] = 3; } // he saw the butt that opened it
            else if (opened) CallTime(d.Index, _cfg.TimeHeadbutt, true);
            if (d.Health <= 0f) { d.Health = 0f; if (!seen && Ref.TimeTicks == 0) Knockdown(d, a, false); else d.Health = 1f; return; }
            if (!seen && !d.Stunned && Tick >= d.StunImmuneUntil && _refRng.Chance(_cfg.HeadbuttStun)) Stun(d, a, 0.3f);
        }

        /// <summary>A free shot while holding in the clinch.</summary>
        private void HoldHit(PunchFighter a, PunchFighter d)
        {
            bool head = _refRng.Chance(0.5f);
            Side side = _refRng.Chance(0.5f) ? Side.Left : Side.Right;
            FoulDamage(a, d, _cfg.HoldHitDamage * a.Style.Power / d.Style.Chin, head, side);
            bool seen = CommitFoul(a, FoulKind.HoldHit, side);
            if (Phase != PunchPhase.Fighting) return;
            if (seen) foreach (PunchFighter f in _f) f.StateTicks = Math.Min(f.StateTicks, 1); // "Break!"
            if (d.Health <= 0f) d.Health = 1f; // nobody goes down in a clinch
        }

        /// <summary>A shot after the bell (blatant: seen, it's a point straight off) or on the break. Never a knockdown.</summary>
        private void LateShot(PunchFighter a, PunchFighter d, bool afterBell)
        {
            Side side = _refRng.Chance(0.5f) ? Side.Left : Side.Right;
            FoulDamage(a, d, _cfg.LateDamage * a.Style.Power / d.Style.Chin, true, side);
            if (d.Health < 1f) d.Health = 1f;
            CommitFoul(a, FoulKind.Late, side, afterBell);
        }

        private void LateShots(bool afterBell)
        {
            float dist = CVec.Distance(_f[0].Position, _f[1].Position);
            if (dist > _cfg.InsideDistance + 40f || _f[0].Down || _f[1].Down) return;
            for (int i = 0; i < 2 && Phase == PunchPhase.Fighting; i++)
                if (WillFoul(_f[i], FoulKind.Late, _cfg.LateChance)) LateShot(_f[i], _f[1 - i], afterBell);
        }

        /// <summary>In close: a headbutt, or an accidental clash of heads.</summary>
        private bool TryHeadbutt(PunchFighter f, PunchFighter o)
        {
            if (o.Down || o.State == FighterState.Clinch) return false;
            if (CVec.Distance(f.Position, o.Position) > _cfg.InsideDistance + 15f) return false;
            if (!WillFoul(f, FoulKind.Headbutt, _cfg.HeadbuttRate * _cfg.Dt)) return false;
            Headbutt(f, o);
            return true;
        }

        private void HeadClash()
        {
            PunchFighter a = _f[0], b = _f[1];
            if (a.Busy && b.Busy) return;
            if (CVec.Distance(a.Position, b.Position) > _cfg.InsideDistance + 10f) return;
            bool ducking = HeadOf(a) == HeadMove.Weave || HeadOf(b) == HeadMove.Weave || a.Defense == Defense.Duck || b.Defense == Defense.Duck;
            if (!ducking || !_refRng.Chance(_cfg.HeadClashRate * _cfg.Dt)) return;
            PunchFighter d = _refRng.Chance(0.5f) ? a : b;
            Side side = _refRng.Chance(0.5f) ? Side.Left : Side.Right;
            d.Health -= 1f;
            if (d.Health < 1f) d.Health = 1f;
            Add(PunchEventType.HeadClash, d.Index, default, 0f, side);
            OpenCut(d, side, _cfg.HeadbuttCut * 0.85f, 1);
            CallTime(d.Index, _cfg.TimeHeadbutt, true);
        }

        // ------------------------------------------------------------ cuts and the doctor

        /// <summary>Opens (or worsens) a cut; cause 1 = clash of heads, 2 = headbutt the ref didn't see, 3 = one he did. True if it's a new cut.</summary>
        private bool OpenCut(PunchFighter d, Side side, float amount, int cause)
        {
            int s = (int)side;
            bool fresh = d.Cut[s] <= 0f;
            float before = d.Cut[s];
            d.Cut[s] = MathF.Min(1f, d.Cut[s] + amount);
            if (fresh) { d.CutCause[s] = cause; d.Stats.Cuts++; Add(PunchEventType.Cut, d.Index, default, d.Cut[s], side); }
            if (before < _cfg.DoctorCut && d.Cut[s] >= _cfg.DoctorCut) Ref.DoctorAfter = true;
            return fresh;
        }

        /// <summary>Punches on a cut open it further; past the doctor's line the ref calls time to have it looked at.</summary>
        private void GrowCut(PunchFighter d, Side side, float dmg)
        {
            int s = (int)side;
            if (d.Cut[s] <= 0f) return;
            float before = d.Cut[s];
            d.Cut[s] = MathF.Min(1f, d.Cut[s] + dmg * _cfg.CutPerDamage);
            if (before < _cfg.DoctorCut && d.Cut[s] >= _cfg.DoctorCut) Ref.DoctorAfter = true;
        }

        /// <summary>The doctor looks at the worse cut. True if he stops the fight.</summary>
        private bool Doctor(PunchFighter f)
        {
            int s = f.Cut[1] > f.Cut[0] ? 1 : 0;
            if (f.Cut[s] < _cfg.DoctorCut || Phase == PunchPhase.Over) return false;
            f.Stats.DoctorChecks++;
            float chance = _cfg.DoctorStopMin + (1f - _cfg.DoctorStopMin) * Clamp01((f.Cut[s] - _cfg.DoctorCut) / MathF.Max(0.01f, 1f - _cfg.DoctorCut));
            bool stop = _refRng.Chance(chance);
            Add(PunchEventType.DoctorCheck, f.Index, default, stop ? 1f : 0f, (Side)s);
            if (stop) StopOnCut(f, s);
            return stop;
        }

        /// <summary>
        /// Stopped on a cut: a headbutt the ref saw disqualifies the man who threw it; a clash of heads (or a headbutt he
        /// missed) is no contest early on and the cards after; a cut from punches is a TKO.
        /// </summary>
        private void StopOnCut(PunchFighter f, int s)
        {
            PunchFighter o = _f[1 - f.Index];
            switch (f.CutCause[s])
            {
                case 3:
                    Add(PunchEventType.Disqualified, o.Index);
                    End(f.Index, FightEnding.Disqualification, $"{f.Name} wins by disqualification in round {Round} ({o.Name}'s headbutt opened the cut)");
                    return;
                case 1:
                case 2:
                    if (Round <= Math.Max(1, (int)MathF.Floor(RoundsTotal * _cfg.NoContestFraction)))
                    {
                        End(-1, FightEnding.NoContest, $"no contest: stopped on a cut from a clash of heads in round {Round}");
                        return;
                    }
                    // The cards so far, with this round scored as it stands.
                    int p0 = 0, p1 = 0;
                    foreach (int[] c in _roundScores) { p0 += c[0]; p1 += c[1]; }
                    if (Phase == PunchPhase.Fighting) { int[] now = ScoreRound(); p0 += now[0]; p1 += now[1]; }
                    if (p0 == p1) End(-1, FightEnding.TechnicalDecision, $"technical draw on the cards, {p0}-{p1} (stopped on a cut in round {Round})");
                    else End(p0 > p1 ? 0 : 1, FightEnding.TechnicalDecision, $"{_f[p0 > p1 ? 0 : 1].Name} wins a technical decision, {Math.Max(p0, p1)}-{Math.Min(p0, p1)} (stopped on a cut in round {Round})");
                    return;
                default:
                    Add(PunchEventType.TechnicalKnockOut, f.Index);
                    End(o.Index, FightEnding.TechnicalKnockOut, $"{o.Name} wins by TKO in round {Round} (the doctor stopped it on a cut)");
                    return;
            }
        }

        // ------------------------------------------------------------ the corners at the ref

        /// <summary>The corner's complaint, heard as the order goes in. Right: he watches that fighter closer. Wrong: he loses patience.</summary>
        private void TakeComplaint(PunchFighter f)
        {
            FoulKind k = f.Orders.Complain;
            if (k == FoulKind.None) return;
            // Heard once, as the orders go in. The orders keep the word (copies online hear it from them too); a new plan built from these drops it.
            f.Stats.Complaints++;
            PunchFighter o = _f[1 - f.Index];
            int since = Tick - (int)MathF.Round(_cfg.ComplaintMemorySeconds * _cfg.TickRate);
            bool right;
            if (k == FoulKind.Any) { right = false; foreach (int t in o.LastFoulTick) right |= t >= since; }
            else if (k == FoulKind.Holding) right = o.ClinchesThisRound >= 2;
            else right = o.LastFoulTick[(int)k] >= since;
            if (right)
            {
                f.Stats.ComplaintsUpheld++;
                Ref.Watch[o.Index] = MathF.Min(2f, Ref.Watch[o.Index] + _cfg.ComplaintWatch);
                Add(PunchEventType.RefWatching, o.Index, default, (float)k);
                return;
            }
            Ref.Annoyed[f.Index] += Ref.Kind == RefKind.Strict ? 0.8f : Ref.Kind == RefKind.LetsThemFight ? 1.5f : 1f;
            if (!Ref.CornerWarned[f.Index] && Ref.Annoyed[f.Index] >= _cfg.AnnoyedWarn)
            {
                Ref.CornerWarned[f.Index] = true;
                f.Stats.CornerWarnings++;
                Add(PunchEventType.CornerWarned, f.Index);
            }
            else if (Ref.CornerWarned[f.Index] && Ref.Annoyed[f.Index] >= _cfg.AnnoyedPoint)
            {
                Ref.Annoyed[f.Index] = _cfg.AnnoyedWarn;
                Deduct(f, FoulKind.None);
            }
        }

        // ------------------------------------------------------------ where he stands

        private void PlaceRef()
        {
            Ref.Position = Centre + new CVec(0f, _cfg.RefDistance * Ref.SideSign);
        }

        private CVec ClampRef(CVec p)
        {
            float lo = 25f, hi = _cfg.RingSize - 25f;
            return new CVec(Math.Clamp(p.X, lo, hi), Math.Clamp(p.Y, lo, hi));
        }

        /// <summary>He walks to a spot square-on to the fighters (closer in a clinch or a time out), switching sides when the ropes are in the way.</summary>
        private void UpdateRef()
        {
            CVec a = _f[0].Position, b = _f[1].Position, mid = (a + b) * 0.5f, axis = (b - a).Normalized;
            bool close = _f[0].State == FighterState.Clinch || Ref.TimeTicks > 0;
            float want = close ? 75f : _cfg.RefDistance;
            if (Tick >= Ref.NextThink)
            {
                float wander = (Ref.Kind == RefKind.Strict ? _cfg.RefWanderStrict : Ref.Kind == RefKind.LetsThemFight ? _cfg.RefWanderLenient : _cfg.RefWanderFair) * MathF.PI / 180f;
                float slow = Ref.Kind == RefKind.Strict ? 0.7f : Ref.Kind == RefKind.LetsThemFight ? 1.4f : 1f;
                Ref.Offset = _refRng.Range(-wander, wander);
                Ref.NextThink = Tick + (int)(_refRng.Range(_cfg.RefThinkMin, _cfg.RefThinkMax) * slow * _cfg.TickRate);
            }
            CVec Spot()
            {
                CVec dir = axis.Left * Ref.SideSign;
                float c = MathF.Cos(close ? 0f : Ref.Offset), s = MathF.Sin(close ? 0f : Ref.Offset);
                return mid + new CVec(dir.X * c - dir.Y * s, dir.X * s + dir.Y * c) * want;
            }
            CVec target = Spot();
            CVec held = ClampRef(target);
            if (CVec.Distance(held, target) > want * 0.5f)
            {
                Ref.SideSign = -Ref.SideSign;
                held = ClampRef(Spot());
            }
            CVec step = held - Ref.Position;
            float len = step.Length, max = _cfg.RefSpeed * _cfg.Dt;
            if (len > max) step = step.Normalized * max;
            CVec p = Ref.Position + step;
            foreach (PunchFighter f in _f)
            {
                CVec d = p - f.Position;
                if (d.Length < 55f) p = f.Position + d.Normalized * 55f;
            }
            Ref.Position = ClampRef(p);
        }

        // ------------------------------------------------------------ stoppages

        /// <summary>
        /// The ref steps in only when a fighter clearly can't go on (designer: rare): eating a run of clean shots without
        /// answering while stunned and badly hurt, or hurt with both eyes shut so he can't see them coming.
        /// The run resets when he lands one himself or a few seconds pass without a clean shot. True if he stopped it.
        /// </summary>
        private bool RefStops(PunchFighter d, PunchFighter a)
        {
            if (Tick - d.LastCleanHitTick > (int)(_cfg.StopRunSeconds * _cfg.TickRate)) d.StunShots = 0;
            d.LastCleanHitTick = Tick;
            d.StunShots++;
            float health = d.Health / _cfg.MaxHealth;
            bool helpless = d.Stunned && health < _cfg.StopStunnedHealth;
            bool wrecked = health < _cfg.StopEyesHealth && d.Eye[0] >= _cfg.StopEyes && d.Eye[1] >= _cfg.StopEyes; // can't see them coming
            if (!(helpless || wrecked) || d.StunShots < StopShots) return false;
            Add(PunchEventType.RefStoppage, d.Index);
            Add(PunchEventType.TechnicalKnockOut, d.Index);
            End(a.Index, FightEnding.TechnicalKnockOut, $"{a.Name} wins by TKO in round {Round} (the referee stopped it)");
            return true;
        }
    }
}
