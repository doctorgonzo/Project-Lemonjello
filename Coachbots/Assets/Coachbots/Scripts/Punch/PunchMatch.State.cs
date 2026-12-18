using System;
using System.IO;

namespace Coachbots.Punch
{
    /// <summary>
    /// The fight's whole state as bytes (Punch! online). A copy of a fight played elsewhere can't be trusted to stay in
    /// step by itself: the same float code gives different last bits on different runtimes (Unity's Mono keeps float
    /// sums in double precision mid-expression; .NET rounds each step), and a bit becomes a different punch in time.
    /// So the server sends its state now and then, and a copy that has drifted loads it. Everything the fight reads
    /// going forward is here; the event log and the statistics are left alone (a copy keeps its own).
    /// </summary>
    public sealed partial class PunchMatch
    {
        public void WriteState(BinaryWriter w)
        {
            w.Write(Tick); w.Write(RoundTick); w.Write(Round); w.Write((byte)Phase); w.Write(_rng.State);
            foreach (PunchFighter f in _f)
            {
                w.Write(f.Position.X); w.Write(f.Position.Y);
                WriteOrders(w, f.Orders);
                w.Write(f.PendingOrders != null);
                if (f.PendingOrders != null) WriteOrders(w, f.PendingOrders);
                w.Write(f.PendingAt); w.Write(f.LastOrderTick);
                w.Write(f.Health); w.Write(f.Stamina);
                for (int s = 0; s < 2; s++) { w.Write(f.Eye[s]); w.Write(f.Cheek[s]); w.Write(f.Ribs[s]); }
                w.Write((byte)f.State); w.Write(f.StateTicks); w.Write(f.StateTotal);
                w.Write(f.Punch == null ? (byte)255 : (byte)f.Punch.Type);
                w.Write((byte)f.PunchSide); w.Write(f.LungePerTick); w.Write(f.PunchDamageMultiplier); w.Write(f.PunchIsCounter);
                w.Write(f.CounterReadyUntil); w.Write((byte)f.Defense); w.Write(f.DefenseFrom); w.Write(f.DefenseUntil);
                w.Write(f.Moving); w.Write(f.ClinchCooldownUntil); w.Write(f.Drift); w.Write(f.DriftUntil);
                w.Write(f.Count); w.Write(f.UpAtCount); w.Write(f.CountTicks); w.Write(f.RequiredCount);
                w.Write(f.KnockdownsThisRound); w.Write(f.RoundDamageDealt);
                // Phase 9.
                w.Write((byte)f.CounterOff); w.Write((byte)f.CounterAgainst);
                for (int i = 0; i < f.Countered.Length; i++) w.Write(f.Countered[i]);
                w.Write(f.PunchIsHaymaker); w.Write(f.HaymakerReadyAt); w.Write(f.StunTicks); w.Write(f.StunTotal); w.Write(f.Burst); w.Write(f.StunImmuneUntil);
                // Phase 10.
                w.Write((byte)f.PunchFoul); w.Write(f.NextFoulAt);
                for (int i = 0; i < f.LastFoulTick.Length; i++) w.Write(f.LastFoulTick[i]);
                for (int s = 0; s < 2; s++) { w.Write(f.Cut[s]); w.Write((byte)f.CutCause[s]); }
                w.Write(f.PointsOffThisRound); w.Write(f.ClinchesThisRound); w.Write(f.StunShots); w.Write(f.LastCleanHitTick);
                w.Write(f.Stats.Warnings); w.Write(f.Stats.PointsDeducted); w.Write(f.Stats.Knockdowns);
            }
            w.Write(_refRng.State); w.Write((byte)Ref.Kind); w.Write(Ref.Position.X); w.Write(Ref.Position.Y); w.Write(Ref.SideSign);
            for (int i = 0; i < 2; i++) { w.Write(Ref.Watch[i]); w.Write(Ref.Annoyed[i]); w.Write(Ref.CornerWarned[i]); }
            w.Write(Ref.TimeTicks); w.Write(Ref.TimeFor); w.Write(Ref.DoctorAfter); w.Write(Ref.Offset); w.Write(Ref.NextThink);
            w.Write(_roundScores.Count);
            foreach (int[] card in _roundScores) { w.Write(card[0]); w.Write(card[1]); }
            w.Write(Result != null);
            if (Result != null)
            {
                w.Write(Result.Winner); w.Write((byte)Result.Ending); w.Write(Result.Round);
                w.Write(Result.Points?[0] ?? 0); w.Write(Result.Points?[1] ?? 0); w.Write(Result.Reason ?? "");
            }
            Crowd.Write(w); // phase 12
            foreach (PunchFighter f in _f) { w.Write(f.Showboating); w.Write(f.NextShowboatAt); }
            // The fight totals the sim itself reads (2026-12-17): stuns taken make the next one easier, and damage dealt
            // settles a fight that's level on the cards. Without them a loaded copy drifted from the original.
            foreach (PunchFighter f in _f) { w.Write(f.Stats.StunsTaken); w.Write(f.Stats.DamageDealtHead); w.Write(f.Stats.DamageDealtBody); }
            foreach (PunchFighter f in _f) { w.Write(f.ComboLeft); w.Write(f.ComboStep); } // combinations (2026-12-18)
        }

        /// <summary>Loads a state <see cref="WriteState"/> wrote (from the same fight: same seed, fighters and rules).</summary>
        /// <summary>
        /// Phase 11: a what-if copy for pricing bets. After ReadState, this sends the fight down its own future (new random
        /// draws from here); the copy is never the fight itself.
        /// </summary>
        public void Reseed(int salt)
        {
            _rng.SetState(_rng.State ^ (ulong)(uint)salt * 0x9E3779B97F4A7C15UL);
            _refRng.SetState(_refRng.State ^ (ulong)(uint)salt * 0xD1B54A32D192ED03UL);
        }

        public void ReadState(BinaryReader r)
        {
            Tick = r.ReadInt32(); RoundTick = r.ReadInt32(); Round = r.ReadInt32(); Phase = (PunchPhase)Math.Min(r.ReadByte(), (byte)2);
            _rng.SetState(r.ReadUInt64());
            foreach (PunchFighter f in _f)
            {
                f.Position = new CVec(r.ReadSingle(), r.ReadSingle());
                f.Orders = ReadOrders(r);
                f.PendingOrders = r.ReadBoolean() ? ReadOrders(r) : null;
                f.PendingAt = r.ReadInt32(); f.LastOrderTick = r.ReadInt32();
                f.Health = r.ReadSingle(); f.Stamina = r.ReadSingle();
                for (int s = 0; s < 2; s++) { f.Eye[s] = r.ReadSingle(); f.Cheek[s] = r.ReadSingle(); f.Ribs[s] = r.ReadSingle(); }
                f.State = (FighterState)Math.Min(r.ReadByte(), (byte)4); f.StateTicks = r.ReadInt32(); f.StateTotal = r.ReadInt32();
                byte punch = r.ReadByte();
                f.Punch = punch < _cfg.Punches.Length ? _cfg.Punches[punch] : null;
                f.PunchSide = (Side)Math.Min(r.ReadByte(), (byte)1); f.LungePerTick = r.ReadSingle(); f.PunchDamageMultiplier = r.ReadSingle(); f.PunchIsCounter = r.ReadBoolean();
                f.CounterReadyUntil = r.ReadInt32(); f.Defense = (Defense)Math.Min(r.ReadByte(), (byte)4); f.DefenseFrom = r.ReadInt32(); f.DefenseUntil = r.ReadInt32();
                f.Moving = r.ReadBoolean(); f.ClinchCooldownUntil = r.ReadInt32(); f.Drift = r.ReadSingle(); f.DriftUntil = r.ReadInt32();
                f.Count = r.ReadInt32(); f.UpAtCount = r.ReadInt32(); f.CountTicks = r.ReadInt32(); f.RequiredCount = r.ReadInt32();
                f.KnockdownsThisRound = r.ReadInt32(); f.RoundDamageDealt = r.ReadSingle();
                f.CounterOff = (CounterOpening)Math.Min(r.ReadByte(), (byte)CounterOpening.StepBack); f.CounterAgainst = (PunchType)Math.Min(r.ReadByte(), (byte)6);
                for (int i = 0; i < f.Countered.Length; i++) f.Countered[i] = r.ReadSingle();
                f.PunchIsHaymaker = r.ReadBoolean(); f.HaymakerReadyAt = r.ReadInt32(); f.StunTicks = r.ReadInt32(); f.StunTotal = r.ReadInt32(); f.Burst = r.ReadSingle(); f.StunImmuneUntil = r.ReadInt32();
                f.PunchFoul = (FoulKind)Math.Min(r.ReadByte(), (byte)FoulKind.Any); f.NextFoulAt = r.ReadInt32();
                for (int i = 0; i < f.LastFoulTick.Length; i++) f.LastFoulTick[i] = r.ReadInt32();
                for (int s = 0; s < 2; s++) { f.Cut[s] = r.ReadSingle(); f.CutCause[s] = Math.Min(r.ReadByte(), (byte)3); }
                f.PointsOffThisRound = r.ReadInt32(); f.ClinchesThisRound = r.ReadInt32(); f.StunShots = r.ReadInt32(); f.LastCleanHitTick = r.ReadInt32();
                f.Stats.Warnings = r.ReadInt32(); f.Stats.PointsDeducted = r.ReadInt32(); f.Stats.Knockdowns = r.ReadInt32();
            }
            _refRng.SetState(r.ReadUInt64()); Ref.Kind = (RefKind)Math.Min(r.ReadByte(), (byte)2);
            Ref.Position = new CVec(r.ReadSingle(), r.ReadSingle()); Ref.SideSign = r.ReadSingle() < 0f ? -1f : 1f;
            for (int i = 0; i < 2; i++) { Ref.Watch[i] = r.ReadSingle(); Ref.Annoyed[i] = r.ReadSingle(); Ref.CornerWarned[i] = r.ReadBoolean(); }
            Ref.TimeTicks = r.ReadInt32(); Ref.TimeFor = r.ReadInt32(); Ref.DoctorAfter = r.ReadBoolean(); Ref.Offset = r.ReadSingle(); Ref.NextThink = r.ReadInt32();
            int cards = Math.Clamp(r.ReadInt32(), 0, 64);
            _roundScores.Clear();
            for (int i = 0; i < cards; i++) _roundScores.Add(new[] { r.ReadInt32(), r.ReadInt32() });
            if (r.ReadBoolean())
                Result = new PunchResult
                {
                    Winner = r.ReadInt32(), Ending = (FightEnding)r.ReadByte(), Round = r.ReadInt32(),
                    Points = new[] { r.ReadInt32(), r.ReadInt32() }, Reason = r.ReadString(),
                };
            else Result = null;
            Crowd.Read(r);
            foreach (PunchFighter f in _f) { f.Showboating = r.ReadBoolean(); f.NextShowboatAt = r.ReadInt32(); }
            foreach (PunchFighter f in _f) { f.Stats.StunsTaken = r.ReadInt32(); f.Stats.DamageDealtHead = r.ReadSingle(); f.Stats.DamageDealtBody = r.ReadSingle(); }
            foreach (PunchFighter f in _f) { f.ComboLeft = Math.Clamp(r.ReadInt32(), 0, PunchOrders.MaxPattern); f.ComboStep = Math.Clamp(r.ReadInt32(), 0, PunchOrders.MaxPattern); }
            Crowd.SkipTo(_events.Count);
        }

        private static void WriteOrders(BinaryWriter w, PunchOrders o)
        {
            w.Write((byte)o.Guard); w.Write((byte)o.Aggression); w.Write((byte)o.Target); w.Write((byte)o.Range);
            w.Write((byte)o.Tempo); w.Write((byte)o.Focus); w.Write(o.GetUpAtCount); w.Write((byte)o.Head);
            w.Write((byte)o.Dirty); w.Write((byte)o.Foul); w.Write((byte)o.Complain); w.Write(o.Showboat);
            w.Write((byte)o.Combo); w.Write(o.Pattern);
        }

        private static PunchOrders ReadOrders(BinaryReader r) => new PunchOrders
        {
            Guard = (Guard)Math.Min(r.ReadByte(), (byte)2), Aggression = (Aggression)Math.Min(r.ReadByte(), (byte)4),
            Target = (Target)Math.Min(r.ReadByte(), (byte)4), Range = (RangePref)Math.Min(r.ReadByte(), (byte)2),
            Tempo = (Tempo)Math.Min(r.ReadByte(), (byte)2), Focus = (Focus)Math.Min(r.ReadByte(), (byte)Focus.CounterAny), GetUpAtCount = Math.Clamp(r.ReadInt32(), 0, 9),
            Head = (HeadMove)Math.Min(r.ReadByte(), (byte)HeadMove.Weave),
            Dirty = (DirtyLevel)Math.Min(r.ReadByte(), (byte)DirtyLevel.Dirty), Foul = (FoulKind)Math.Min(r.ReadByte(), (byte)FoulKind.Any),
            Complain = (FoulKind)Math.Min(r.ReadByte(), (byte)FoulKind.Any), Showboat = r.ReadBoolean(),
            Combo = (ComboStyle)Math.Min(r.ReadByte(), (byte)ComboStyle.Combos), Pattern = PunchOrders.CleanPattern(r.ReadInt32()),
        };
    }
}
