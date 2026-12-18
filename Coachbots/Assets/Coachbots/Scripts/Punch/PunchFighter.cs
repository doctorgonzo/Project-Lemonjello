namespace Coachbots.Punch
{
    public enum FighterState { Idle, WindUp, Recover, Down, Clinch }
    public enum Defense { None, Block, Slip, Duck, StepBack }

    /// <summary>Running totals for one fighter over the whole fight.</summary>
    public sealed class FighterStats
    {
        public int Thrown, Landed, BlockedByOpponent, Whiffed, Countered, Slipped, Ducked, SteppedBack, Blocked;
        public readonly int[] ThrownByType = new int[7];
        public float DamageDealtHead, DamageDealtBody, HeadTaken, BodyTaken;
        public readonly float[] CheekTaken = new float[2];
        public readonly float[] RibsTaken = new float[2];
        /// <summary>Stamina drained by the opponent's body shots.</summary>
        public float StaminaDrainedByBody;
        /// <summary>Stamina regained, and ticks spent regaining (for regen-rate checks).</summary>
        public float StaminaRegained;
        public int BodyKnockdowns;
        /// <summary>Counter punches (thrown off a slip or duck) that landed.</summary>
        public int CounterShotsLanded;
        /// <summary>Defences picked in time, by Defense.</summary>
        public readonly int[] DefensesChosen = new int[5];
        public float StaminaSpent;
        public int Knockdowns;
        /// <summary>Sum and count of wind-up lengths actually used (ticks), for checking that tiredness slows punches.</summary>
        public long WindUpTicks;
        public int WindUps;
        /// <summary>Sum of the distance to the opponent, sampled every tick of a round (for range checks).</summary>
        public double DistanceSum;
        public long DistanceSamples;
        /// <summary>Ticks spent within the ropes margin.</summary>
        public long TicksOnRopes;
        /// <summary>Defensive reactions that came too late to do anything (for eye-damage checks), and those in time.</summary>
        public int ReactionsLate, ReactionsInTime;
        /// <summary>Head punches that came at each side of this fighter, and how many it stopped (blocked, slipped, ducked).</summary>
        public readonly int[] HeadPunchesAt = new int[2];
        public readonly int[] HeadPunchesStopped = new int[2];
        /// <summary>Phase 9: perfect blocks, head shots weaved without reacting, stuns taken and caused, orders half-heard while stunned.</summary>
        public int Parried, Weaved, StunsTaken, StunsCaused, Misheard;
        /// <summary>Haymakers thrown and landed (phase 9).</summary>
        public int HaymakersThrown, HaymakersLanded, HaymakersBlocked;
        /// <summary>Counters this fighter ate, by the punch of his that they answered.</summary>
        public readonly int[] CounteredOff = new int[7];
        /// <summary>Phase 10: fouls thrown and seen (by FoulKind), warnings, points off, complaints made and upheld, corner warnings, cuts.</summary>
        public readonly int[] FoulsThrown = new int[8], FoulsSeen = new int[8];
        public int Warnings, PointsDeducted, Complaints, ComplaintsUpheld, CornerWarnings, Cuts, DoctorChecks, TimeOuts;
        public int TotalFouls { get { int n = 0; foreach (int x in FoulsThrown) n += x; return n; } }
        public int TotalSeen { get { int n = 0; foreach (int x in FoulsSeen) n += x; return n; } }

        public float AverageDistance => DistanceSamples > 0 ? (float)(DistanceSum / DistanceSamples) : 0f;
        public float AverageWindUp => WindUps > 0 ? (float)WindUpTicks / WindUps : 0f;
    }

    /// <summary>One boxer: body state, what it's doing this tick, and its standing orders.</summary>
    public sealed class PunchFighter
    {
        public readonly int Index;
        public readonly string Name;
        public CVec Position;

        // --- Orders ---
        public PunchOrders Orders;
        public PunchOrders PendingOrders;
        public int PendingAt = -1;
        public int LastOrderTick = int.MinValue / 2;

        // --- Body ---
        public float Health, Stamina;
        /// <summary>Indexed by Side: 0 = left, 1 = right (from this fighter's point of view). 0 = unhurt, 1 = as bad as it gets.</summary>
        public readonly float[] Eye = new float[2];
        public readonly float[] Cheek = new float[2];
        public readonly float[] Ribs = new float[2];

        // --- This tick ---
        public FighterState State;
        public int StateTicks;
        /// <summary>How long the current state was set to last (for the view: how far through a wind-up). Not hashed.</summary>
        public int StateTotal;
        public PunchSpec Punch;
        /// <summary>Which side of the opponent the current punch will land on (cheek or ribs).</summary>
        public Side PunchSide;
        /// <summary>How far the fighter steps in each tick of the current wind-up.</summary>
        public float LungePerTick;
        public float PunchDamageMultiplier = 1f;
        public bool PunchIsCounter;
        public int CounterReadyUntil = -1;
        /// <summary>What opened the counter window, and the punch it made miss (an adapting fighter throws that one less).</summary>
        public CounterOpening CounterOff;
        public PunchType CounterAgainst;
        /// <summary>How often each of its punches has been countered lately (halves each break): an adapting fighter throws those less.</summary>
        public readonly float[] Countered = new float[7];
        /// <summary>The current punch is a haymaker; no haymaker before this tick.</summary>
        public bool PunchIsHaymaker;
        public int HaymakerReadyAt;
        /// <summary>A combination in progress: punches still to come after this one, and which punch of it this is (0 = the first).</summary>
        public int ComboLeft, ComboStep;
        /// <summary>Stunned (phase 9): ticks left, and how long it was set to last (the view's wobble). Recent head damage, fading.</summary>
        public int StunTicks, StunTotal, StunImmuneUntil;
        public float Burst;
        /// <summary>Phase 10: the current punch is a foul (a low blow or rabbit punch); no foul before NextFoulAt.</summary>
        public FoulKind PunchFoul;
        public int NextFoulAt;
        /// <summary>The last tick he fouled with each kind (seen or not: a corner's complaint about it is right).</summary>
        public readonly int[] LastFoulTick = { -99999, -99999, -99999, -99999, -99999, -99999, -99999, -99999 };
        /// <summary>A cut over each eye (0-1).</summary>
        public readonly float[] Cut = new float[2];
        /// <summary>What opened each cut: 0 punches, 1 a clash of heads, 2 a headbutt the ref missed, 3 one he saw.</summary>
        public readonly int[] CutCause = new int[2];
        /// <summary>Points off this round (the cards), clinches started this round (holding), clean shots eaten in a row without answering (and when the last one landed).</summary>
        public int PointsOffThisRound, ClinchesThisRound, StunShots, LastCleanHitTick = -99999;
        /// <summary>Phase 12: showing off right now (hands down, waving him in), and the tick he may do it again.</summary>
        public bool Showboating;
        public int NextShowboatAt;
        public Defense Defense;
        public int DefenseFrom, DefenseUntil;
        public bool Moving;
        public int ClinchCooldownUntil;
        public float Drift;
        public int DriftUntil;

        // --- Knockdowns ---
        public int Count, UpAtCount, CountTicks;
        /// <summary>The count this fighter's body needs before it can get up (10 = it can't: knocked out).</summary>
        public int RequiredCount;
        public int KnockdownsThisRound;
        public float RoundDamageDealt;

        public readonly FighterStats Stats = new FighterStats();
        /// <summary>Its body and habits (phase 7): an ordinary fighter unless it's one of the opponents.</summary>
        public PunchStyle Style = PunchStyle.Standard;

        public PunchFighter(int index, string name, PunchConfig c, PunchOrders orders)
        {
            Index = index; Name = name;
            Orders = (orders ?? new PunchOrders()).Clone();
            Health = c.MaxHealth; Stamina = c.MaxStamina;
        }

        public bool Down => State == FighterState.Down;
        public bool Stunned => StunTicks > 0;
        public bool Busy => State == FighterState.WindUp || State == FighterState.Recover;
    }
}
