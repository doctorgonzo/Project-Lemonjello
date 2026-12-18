using System;

namespace Coachbots.Punch
{
    public enum Guard { Low, Normal, High }
    public enum Aggression { Survive, Patient, Steady, Pressure, AllOut }
    /// <summary>Where to punch. LeftSide / RightSide mean the opponent's left or right side (cheek or ribs), from the opponent's point of view.</summary>
    public enum Target { Mixed, Head, Body, LeftSide, RightSide }
    public enum RangePref { Inside, Mid, Outside }
    public enum Tempo { Slow, Normal, Busy }
    /// <summary>One extra instruction at a time.</summary>
    /// <summary>One extra instruction at a time. Parry and the counter-on-a-punch focuses are phase 9 (appended: wire and state keep the old numbers).</summary>
    public enum Focus { None, CounterRight, WorkJab, GoForKO, ClinchWhenHurt, CircleLeft, CircleRight, StayOffRopes, ProtectLeft, ProtectRight, Parry, CounterJab, CounterHook, CounterAny }
    /// <summary>Head movement between punches (phase 9): planted and shelled up, ordinary, or bobbing and weaving.</summary>
    public enum HeadMove { Still, Move, Weave }
    /// <summary>How dirty to fight (phase 10): never, only when the ref can't see it, or whenever it pays.</summary>
    public enum DirtyLevel { Clean, Sneaky, Dirty }
    /// <summary>
    /// The fouls (phase 10). In orders: the one to go for (Any: whatever's there). In a complaint: what the corner says he's
    /// doing (None: no complaint). Holding is the ref's call on a fighter who keeps clinching, never ordered.
    /// </summary>
    public enum FoulKind { None, LowBlow, Headbutt, Rabbit, HoldHit, Late, Holding, Any }
    /// <summary>The referee's way (phase 10): sees more and stops sooner, or lets them fight.</summary>
    public enum RefKind { Fair, Strict, LetsThemFight }

    public enum Side { Left, Right }
    public enum Zone { Head, Body }

    public enum PunchType { Jab, Cross, LeadHook, RearHook, Uppercut, LeadBodyHook, RearBodyHook }

    /// <summary>
    /// A fighter's standing game plan: what the corner last told it. The fighter keeps following it until new orders
    /// arrive, and always tries; it only falls short where its body can't do it (stamina, damage, the ropes).
    /// </summary>
    /// <summary>
    /// How the punches come (designer 2026-12-18: "we need a way to tell the bots to throw combos or single punches").
    /// Mixed: as he sees fit, one at a time (how every fighter fought before). Singles: one hard, clean shot at a time,
    /// then back behind the guard. Combos: punches in bunches, two to four with barely a breath between them.
    /// </summary>
    public enum ComboStyle : byte { Mixed, Singles, Combos }

    [Serializable]
    public sealed class PunchOrders
    {
        public Guard Guard = Guard.Normal;
        public Aggression Aggression = Aggression.Steady;
        public Target Target = Target.Mixed;
        public RangePref Range = RangePref.Mid;
        public Tempo Tempo = Tempo.Normal;
        public Focus Focus = Focus.None;
        public HeadMove Head = HeadMove.Move;
        /// <summary>Phase 10: how dirty to fight, and the foul to go for.</summary>
        public DirtyLevel Dirty = DirtyLevel.Clean;
        public FoulKind Foul = FoulKind.Any;
        /// <summary>The corner shouting at the ref (phase 10): heard once when the order goes in, then cleared. None = no complaint.</summary>
        public FoulKind Complain = FoulKind.None;
        /// <summary>Phase 12: play to the crowd: between exchanges he drops his hands and waves the other man in (the house loves it or hates it; he's open while he does).</summary>
        public bool Showboat;
        /// <summary>When knocked down, don't get up before this count (0 = as soon as possible). "Stay down till eight" = 8.</summary>
        public int GetUpAtCount;
        public ComboStyle Combo = ComboStyle.Mixed;
        /// <summary>A set combination to throw ("one-two", "jab, cross, hook"), packed by <see cref="Pack"/>: 0 is none
        /// (in bunches he picks his own). Used while Combo is Combos.</summary>
        public int Pattern;

        public const int MaxPattern = 4;

        /// <summary>Up to four punches, in order, as one number.</summary>
        public static int Pack(params PunchType[] punches)
        {
            int v = 0;
            for (int i = 0; i < punches.Length && i < MaxPattern; i++) v |= ((int)punches[i] + 1) << (i * 4);
            return v;
        }

        /// <summary>A packed pattern from anywhere (the wire, a save): bad punches end it there; one punch alone is no combination.</summary>
        public static int CleanPattern(int packed)
        {
            int v = 0, n = 0;
            for (; n < MaxPattern; n++)
            {
                int code = (packed >> (n * 4)) & 15;
                if (code < 1 || code > (int)PunchType.RearBodyHook + 1) break;
                v |= code << (n * 4);
            }
            return n >= 2 ? v : 0;
        }

        public int PatternLength { get { int n = 0; while (n < MaxPattern && ((Pattern >> (n * 4)) & 15) != 0) n++; return n; } }
        public PunchType PatternAt(int i) => (PunchType)(((Pattern >> (i * 4)) & 15) - 1);

        public PunchOrders Clone() => (PunchOrders)MemberwiseClone();

        /// <summary>The same standing plan (what was shouted at the ref isn't part of it). One list of fields, for everyone who asks.</summary>
        public bool SamePlan(PunchOrders b) =>
            b != null && Guard == b.Guard && Aggression == b.Aggression && Target == b.Target && Range == b.Range && Tempo == b.Tempo && Focus == b.Focus && Head == b.Head
            && GetUpAtCount == b.GetUpAtCount && Dirty == b.Dirty && Foul == b.Foul && Showboat == b.Showboat && Combo == b.Combo && Pattern == b.Pattern;

        /// <summary>As bytes: the wire and the fight's saved state use the same ones.</summary>
        public void Write(System.IO.BinaryWriter w)
        {
            w.Write((byte)Guard); w.Write((byte)Aggression); w.Write((byte)Target); w.Write((byte)Range);
            w.Write((byte)Tempo); w.Write((byte)Focus); w.Write(GetUpAtCount); w.Write((byte)Head);
            w.Write((byte)Dirty); w.Write((byte)Foul); w.Write((byte)Complain); w.Write(Showboat);
            w.Write((byte)Combo); w.Write(Pattern);
        }

        /// <summary>Reads what <see cref="Write"/> wrote. A value that isn't one falls back to the ordinary plan's.</summary>
        public static PunchOrders Read(System.IO.BinaryReader r)
        {
            T E<T>(T otherwise) where T : struct, Enum
            {
                T v = (T)Enum.ToObject(typeof(T), r.ReadByte());
                return Enum.IsDefined(typeof(T), v) ? v : otherwise;
            }
            var o = new PunchOrders
            {
                Guard = E(Guard.Normal), Aggression = E(Aggression.Steady), Target = E(Target.Mixed), Range = E(RangePref.Mid),
                Tempo = E(Tempo.Normal), Focus = E(Focus.None), GetUpAtCount = Math.Clamp(r.ReadInt32(), 0, 9), Head = E(HeadMove.Move),
                Dirty = E(DirtyLevel.Clean), Foul = E(FoulKind.Any), Complain = E(FoulKind.None), Showboat = r.ReadBoolean(),
                Combo = E(ComboStyle.Mixed), Pattern = CleanPattern(r.ReadInt32()),
            };
            if (o.Foul == FoulKind.None) o.Foul = FoulKind.Any;
            return o;
        }

        /// <summary>A new plan built from this one: the same orders, without the last words for the ref (they were said once).</summary>
        public PunchOrders Next() { PunchOrders o = Clone(); o.Complain = FoulKind.None; return o; }

        public override string ToString() =>
            $"guard {Guard}, {Aggression}, target {Target}, {Range}, tempo {Tempo}" + (Head != HeadMove.Move ? $", head {Head}" : "") + (Combo != ComboStyle.Mixed ? $", {Combo}" + (Pattern != 0 ? $" {PunchVoice.PatternWire(Pattern)}" : "") : "") + (Dirty != DirtyLevel.Clean ? $", {Dirty} ({Foul})" : "") + (Complain != FoulKind.None ? $", ref: {Complain}" : "") + (Showboat ? ", showboat" : "") + (Focus != Focus.None ? $", {Focus}" : "") + (GetUpAtCount > 0 ? $", up at {GetUpAtCount}" : "");
    }

    /// <summary>One punch's timing and numbers. Times are in ticks.</summary>
    [Serializable]
    public sealed class PunchSpec
    {
        public PunchType Type;
        public Side Hand;
        public Zone Zone;
        /// <summary>The visible wind-up (the tell): the punch lands at its end.</summary>
        public int WindUpTicks;
        public int RecoverTicks;
        public float Damage;
        public float Stamina;
        public float Reach;
        /// <summary>How far the puncher steps in during the wind-up.</summary>
        public float Lunge;
        /// <summary>Straight punches are slipped well and ducked badly; hooks the other way round.</summary>
        public bool Straight;

        public PunchSpec() { }
        public PunchSpec(PunchType type, Side hand, Zone zone, int windUp, int recover, float damage, float stamina, float reach, float lunge, bool straight)
        {
            Type = type; Hand = hand; Zone = zone; WindUpTicks = windUp; RecoverTicks = recover; Damage = damage; Stamina = stamina; Reach = reach; Lunge = lunge; Straight = straight;
        }
    }

    public enum PunchEventType
    {
        Thrown, Landed, Blocked, Slipped, Ducked, SteppedBack, Whiffed, Countered, Interrupted,
        Clinch, Knockdown, GetUp, KnockOut, TechnicalKnockOut, RoundEnd, FightEnd, OrdersHeard, OrdersApplied,
        // Phase 9: defence craft and haymakers.
        Parried, Weaved, Stunned, StunCleared, Misheard, Haymaker, HaymakerLanded,
        // Phase 10: fouls and the referee. Value carries the FoulKind where there is one.
        Foul, FoulSeen, Warning, PointDeducted, Disqualified, RefBreak, RefTime, RefResume, RefWatching, CornerWarned,
        Cut, HeadClash, DoctorCheck, RefStoppage,
        // Phase 12: playing to the crowd.
        Showboat,
    }

    /// <summary>What opened a fighter's counter window (phase 9): the counter it throws fits it.</summary>
    public enum CounterOpening : byte { None, Slip, Duck, Parry, Weave, StepBack }

    /// <summary>A plan taking effect: whose, from when (round and round clock), and what it was.</summary>
    public struct OrderChange
    {
        public int Fighter, Round, RoundTick, Tick;
        public PunchOrders Orders;
    }

    public struct PunchEvent
    {
        public int Tick;
        public int Round;
        public PunchEventType Type;
        /// <summary>The fighter it happened to or who did it (the puncher for punch events).</summary>
        public int Fighter;
        public PunchType Punch;
        /// <summary>Damage dealt, count reached, or similar.</summary>
        public float Value;
        /// <summary>For landed punches: which side of the target was hit (cheek for head punches, ribs for body punches).</summary>
        public Side Side;

        public override string ToString() => $"r{Round} t{Tick} {Type} f{Fighter} {Punch} {Value:0.#} {Side}";
    }

    public enum FightEnding { None, KnockOut, TechnicalKnockOut, Decision, Draw, Disqualification, NoContest, TechnicalDecision }

    public sealed class PunchResult
    {
        /// <summary>0 or 1, or -1 for a draw.</summary>
        public int Winner;
        public FightEnding Ending;
        public int Round;
        /// <summary>Total judges' points per fighter (decisions).</summary>
        public int[] Points;
        public string Reason;
    }

    /// <summary>A small 2D vector (the sim has no engine references).</summary>
    public struct CVec
    {
        public float X, Y;
        public CVec(float x, float y) { X = x; Y = y; }
        public static CVec operator +(CVec a, CVec b) => new CVec(a.X + b.X, a.Y + b.Y);
        public static CVec operator -(CVec a, CVec b) => new CVec(a.X - b.X, a.Y - b.Y);
        public static CVec operator *(CVec a, float s) => new CVec(a.X * s, a.Y * s);
        public float Length => MathF.Sqrt(X * X + Y * Y);
        public CVec Normalized { get { float l = Length; return l > 1e-5f ? new CVec(X / l, Y / l) : new CVec(1f, 0f); } }
        /// <summary>This vector turned 90 degrees to the left.</summary>
        public CVec Left => new CVec(-Y, X);
        public static float Distance(CVec a, CVec b) => (a - b).Length;
    }
}
