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
            }
            w.Write(_roundScores.Count);
            foreach (int[] card in _roundScores) { w.Write(card[0]); w.Write(card[1]); }
            w.Write(Result != null);
            if (Result != null)
            {
                w.Write(Result.Winner); w.Write((byte)Result.Ending); w.Write(Result.Round);
                w.Write(Result.Points?[0] ?? 0); w.Write(Result.Points?[1] ?? 0); w.Write(Result.Reason ?? "");
            }
        }

        /// <summary>Loads a state <see cref="WriteState"/> wrote (from the same fight: same seed, fighters and rules).</summary>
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
            }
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
        }

        private static void WriteOrders(BinaryWriter w, PunchOrders o)
        {
            w.Write((byte)o.Guard); w.Write((byte)o.Aggression); w.Write((byte)o.Target); w.Write((byte)o.Range);
            w.Write((byte)o.Tempo); w.Write((byte)o.Focus); w.Write(o.GetUpAtCount);
        }

        private static PunchOrders ReadOrders(BinaryReader r) => new PunchOrders
        {
            Guard = (Guard)Math.Min(r.ReadByte(), (byte)2), Aggression = (Aggression)Math.Min(r.ReadByte(), (byte)4),
            Target = (Target)Math.Min(r.ReadByte(), (byte)4), Range = (RangePref)Math.Min(r.ReadByte(), (byte)2),
            Tempo = (Tempo)Math.Min(r.ReadByte(), (byte)2), Focus = (Focus)Math.Min(r.ReadByte(), (byte)9), GetUpAtCount = Math.Clamp(r.ReadInt32(), 0, 9),
        };
    }
}
