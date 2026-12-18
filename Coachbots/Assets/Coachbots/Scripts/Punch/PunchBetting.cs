using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Coachbots.Punch
{
    // Phase 11: spectator betting with play money. Engine-free and deterministic: prices come from simulating the fight
    // many times (from the start, or from its current state), and betting never touches the fight itself.

    public enum BetMarket : byte { Winner, Method, Round, Flash }
    public enum BetStatus : byte { Open, Won, Lost, Void }
    public enum FlashKind : byte { MoreHooks, MoreBody, MoreJabs, Knockdown, NextHaymaker, RefWarns, TenPlus }

    /// <summary>Everything needed to build a fresh copy of a fight (the sims start from one).</summary>
    public sealed class FightSpec
    {
        public PunchConfig Config = new PunchConfig();
        public int Seed;
        public bool Title;
        public string[] Names = { "RED", "BLUE" };
        public PunchStyle[] Styles = { null, null };
        public RefKind Ref = RefKind.Fair;
        /// <summary>Which sides a computer corner drives (the AI card: both). A coached side keeps its current orders in the sims.</summary>
        public bool[] Cpu = { true, true };

        public PunchMatch Build() =>
            new PunchMatch(Config, Seed, new PunchOrders(), new PunchOrders(), Title, Names[0], Names[1], Styles[0], Styles[1], Ref);
    }

    /// <summary>A play-money bankroll and its record. Never real money: nothing to buy, nothing to cash out.</summary>
    public sealed class PunchWallet
    {
        public const long Start = 1000, TopUpTo = 500, MinBet = 10;
        public long Chips = Start;
        /// <summary>The last day (yyyy-MM-dd) a top-up was given.</summary>
        public string LastTopUp = "";
        public int Bets, BetsWon, FlashAnswered, FlashRight;
        public long Wagered, Returned, BiggestWin;

        /// <summary>Broke (under TopUpTo)? Once a day, back up to TopUpTo. True when it topped up.</summary>
        public bool TopUp(string today)
        {
            if (Chips >= TopUpTo || LastTopUp == today) return false;
            Chips = TopUpTo; LastTopUp = today;
            return true;
        }

        public string Save()
        {
            var sb = new StringBuilder();
            sb.Append("chips=").Append(Chips).Append('\n').Append("topup=").Append(LastTopUp).Append('\n')
              .Append("bets=").Append(Bets).Append('\n').Append("won=").Append(BetsWon).Append('\n')
              .Append("flash=").Append(FlashAnswered).Append('\n').Append("flashright=").Append(FlashRight).Append('\n')
              .Append("wagered=").Append(Wagered).Append('\n').Append("returned=").Append(Returned).Append('\n').Append("biggest=").Append(BiggestWin).Append('\n');
            return sb.ToString();
        }

        public static PunchWallet Load(string text)
        {
            var w = new PunchWallet();
            if (string.IsNullOrEmpty(text)) return w;
            foreach (string line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                long.TryParse(v, out long n);
                switch (k)
                {
                    case "chips": w.Chips = Math.Max(0, n); break;
                    case "topup": w.LastTopUp = v; break;
                    case "bets": w.Bets = (int)n; break;
                    case "won": w.BetsWon = (int)n; break;
                    case "flash": w.FlashAnswered = (int)n; break;
                    case "flashright": w.FlashRight = (int)n; break;
                    case "wagered": w.Wagered = n; break;
                    case "returned": w.Returned = n; break;
                    case "biggest": w.BiggestWin = n; break;
                }
            }
            return w;
        }
    }

    public sealed class PunchBet
    {
        public BetMarket Market;
        public int Option;
        public long Stake;
        /// <summary>Decimal odds when placed: a win returns Stake × Odds.</summary>
        public float Odds;
        public int PlacedRound;
        public BetStatus Status;
        public long Payout;
        /// <summary>The words on the slip ("ANN TO WIN", "BY KO/TKO").</summary>
        public string Label = "";
    }

    /// <summary>The prices: per market, each option's chance (from sims) and its decimal odds (with the house's margin).</summary>
    public sealed class PunchBoard
    {
        public int Round, Sims;
        public float[][] Prob = new float[3][];
        public float[][] Odds = new float[3][];
        public string[][] Labels = new string[3][];
        public int[][] Counts = new int[3][];

        public float Chance(BetMarket m, int option) => Prob[(int)m][option];
        public float Price(BetMarket m, int option) => Odds[(int)m][option];
    }

    /// <summary>A question from the bookie: a free answer pays a bonus if right. Measured from the lock to the bell.</summary>
    public sealed class FlashQuestion
    {
        public FlashKind Kind;
        public int Fighter = -1;
        public int Round;
        /// <summary>The tick the sims priced from, and the tick answers lock (counting starts there).</summary>
        public int PricedTick, LockTick;
        public string Text = "";
        public string[] Options = Array.Empty<string>();
        public float[] Prob = Array.Empty<float>();
        /// <summary>Bonus chips each right answer pays.</summary>
        public long[] Pays = Array.Empty<long>();
        /// <summary>-1 until answered.</summary>
        public int Answer = -1;
        /// <summary>-1 until the bell.</summary>
        public int Result = -1;
        public bool Settled => Result >= 0;
    }

    public static class PunchOdds
    {
        public const float Margin = 0.05f;
        public const float MinOdds = 1.01f, MaxOdds = 51f;
        public const long FlashBase = 25;

        // ------------------------------------------------------------ outcomes

        public static int WinnerOption(PunchResult r) => r.Ending == FightEnding.NoContest ? -1 : r.Winner < 0 ? 2 : r.Winner;

        public static int MethodOption(PunchResult r) => r.Ending switch
        {
            FightEnding.KnockOut or FightEnding.TechnicalKnockOut => 0,
            FightEnding.Decision or FightEnding.Draw or FightEnding.TechnicalDecision => 1,
            _ => 2,
        };

        /// <summary>The round it was stopped in (0-based), or RoundsTotal for "goes the distance".</summary>
        public static int RoundOption(PunchResult r, int roundsTotal) =>
            r.Ending == FightEnding.Decision || r.Ending == FightEnding.Draw ? roundsTotal : Math.Clamp(r.Round - 1, 0, roundsTotal - 1);

        public static int Option(BetMarket m, PunchResult r, int roundsTotal) => m switch
        {
            BetMarket.Winner => WinnerOption(r),
            BetMarket.Method => MethodOption(r),
            _ => RoundOption(r, roundsTotal),
        };

        public static string[] LabelsFor(BetMarket m, PunchMatch fight)
        {
            if (m == BetMarket.Winner) return new[] { fight.Fighters[0].Name.ToUpperInvariant(), fight.Fighters[1].Name.ToUpperInvariant(), "DRAW" };
            if (m == BetMarket.Method) return new[] { "KO / TKO", "ON THE CARDS", "DQ / NO CONTEST" };
            var l = new string[fight.RoundsTotal + 1];
            for (int i = 0; i < fight.RoundsTotal; i++) l[i] = $"STOPPED IN {i + 1}";
            l[fight.RoundsTotal] = "GOES THE DISTANCE";
            return l;
        }

        public static float OddsFor(float p, float margin = Margin) => Math.Clamp(1f / (MathF.Max(p, 0.001f) * (1f + margin)), MinOdds, MaxOdds);

        // ------------------------------------------------------------ sims

        /// <summary>
        /// Plays a copy of the fight to its end: from the start (state null) or from a snapshot, sent down its own future by
        /// <paramref name="salt"/>. Computer corners drive the Cpu sides; the others keep the orders they have.
        /// </summary>
        public static PunchMatch Play(FightSpec spec, byte[] state, int salt, Func<PunchMatch, bool> stop = null)
        {
            PunchMatch m = spec.Build();
            if (state != null) using (var r = new BinaryReader(new MemoryStream(state))) m.ReadState(r);
            m.Reseed(salt);
            var corners = new PunchCpuCorner[2];
            for (int i = 0; i < 2; i++) if (spec.Cpu[i]) corners[i] = new PunchCpuCorner(i, spec.Styles[i], spec.Seed ^ salt);
            if (state == null)
                for (int i = 0; i < 2; i++) if (corners[i] != null) m.GiveOrders(i, corners[i].PlanFor(m, 1, out _), out _);
            int guard = 0, max = (m.RoundsTotal + 1) * (m.Config.RoundTicks + 60 * m.Config.TickRate);
            while (!m.IsOver && guard++ < max)
            {
                if (stop != null && stop(m)) break;
                if (m.Phase == PunchPhase.BetweenRounds)
                {
                    for (int i = 0; i < 2; i++) if (corners[i] != null) m.GiveOrders(i, corners[i].PlanFor(m, m.Round + 1, out _), out _);
                    m.StartNextRound();
                    continue;
                }
                for (int i = 0; i < 2; i++) corners[i]?.During(m, out _);
                m.Step();
            }
            return m;
        }

        public static byte[] Snapshot(PunchMatch m)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) m.WriteState(w);
            return ms.ToArray();
        }

        /// <summary>The board: <paramref name="sims"/> copies played out (in parallel; the same answer on any machine).</summary>
        public static PunchBoard Price(FightSpec spec, byte[] state, int sims, int salt, PunchMatch labelsFrom = null)
        {
            var results = new PunchResult[sims];
            Parallel.For(0, sims, i => { results[i] = Play(spec, state, salt * 7919 + i * 104729 + 1).Result; });
            PunchMatch shape = labelsFrom ?? spec.Build();
            int rounds = shape.RoundsTotal;
            var b = new PunchBoard { Sims = sims, Round = shape.Round };
            for (int k = 0; k < 3; k++)
            {
                var market = (BetMarket)k;
                int n = market == BetMarket.Round ? rounds + 1 : 3;
                var count = new int[n];
                int counted = 0;
                foreach (PunchResult r in results)
                {
                    if (r == null) continue;
                    int o = Option(market, r, rounds);
                    if (o < 0) continue;
                    count[o]++; counted++;
                }
                b.Counts[k] = count;
                b.Prob[k] = new float[n];
                b.Odds[k] = new float[n];
                for (int o = 0; o < n; o++)
                {
                    float p = (count[o] + 0.5f) / (counted + 0.5f * n);
                    b.Prob[k][o] = p;
                    b.Odds[k][o] = OddsFor(p);
                }
                b.Labels[k] = LabelsFor(market, shape);
            }
            return b;
        }

        // ------------------------------------------------------------ flash bets

        private static bool IsHook(PunchType t) => t == PunchType.LeadHook || t == PunchType.RearHook;

        /// <summary>The answer to a flash question in a fight that has played past the bell (or ended): counted from the lock tick, in its round.</summary>
        public static int FlashOutcome(FlashKind kind, int fighter, int round, int fromTick, IReadOnlyList<PunchEvent> events)
        {
            int[] hooks = new int[2], body = new int[2], jabs = new int[2], landed = new int[2];
            bool down = false, warned = false;
            int firstHaymaker = -1;
            foreach (PunchEvent e in events)
            {
                if (e.Round != round || e.Tick < fromTick || e.Fighter < 0 || e.Fighter > 1) continue;
                switch (e.Type)
                {
                    case PunchEventType.Landed:
                        landed[e.Fighter]++;
                        if (IsHook(e.Punch)) hooks[e.Fighter]++;
                        else if (PunchReport.IsBody(e.Punch)) body[e.Fighter]++;
                        else if (e.Punch == PunchType.Jab) jabs[e.Fighter]++;
                        break;
                    case PunchEventType.HaymakerLanded: if (firstHaymaker < 0) firstHaymaker = e.Fighter; break;
                    case PunchEventType.Knockdown: down = true; break;
                    case PunchEventType.Warning: case PunchEventType.PointDeducted: case PunchEventType.Disqualified: warned = true; break;
                }
            }
            static int More(int[] c) => c[0] > c[1] ? 0 : c[1] > c[0] ? 1 : 2;
            return kind switch
            {
                FlashKind.MoreHooks => More(hooks),
                FlashKind.MoreBody => More(body),
                FlashKind.MoreJabs => More(jabs),
                FlashKind.Knockdown => down ? 0 : 1,
                FlashKind.NextHaymaker => firstHaymaker >= 0 ? firstHaymaker : 2,
                FlashKind.RefWarns => warned ? 0 : 1,
                _ => landed[Math.Clamp(fighter, 0, 1)] >= 10 ? 0 : 1,
            };
        }

        private static (FlashKind kind, int fighter)[] Candidates() => new[]
        {
            (FlashKind.MoreHooks, -1), (FlashKind.MoreBody, -1), (FlashKind.MoreJabs, -1), (FlashKind.Knockdown, -1),
            (FlashKind.NextHaymaker, -1), (FlashKind.RefWarns, -1), (FlashKind.TenPlus, 0), (FlashKind.TenPlus, 1),
        };

        public static string FlashText(FlashKind k, string who) => k switch
        {
            FlashKind.MoreHooks => "WHO LANDS MORE HOOKS FROM HERE TO THE BELL?",
            FlashKind.MoreBody => "WHO LANDS MORE BODY SHOTS BEFORE THE BELL?",
            FlashKind.MoreJabs => "WHO LANDS MORE JABS BEFORE THE BELL?",
            FlashKind.Knockdown => "ANYBODY HIT THE CANVAS BEFORE THE BELL?",
            FlashKind.NextHaymaker => "WHO LANDS THE NEXT HAYMAKER?",
            FlashKind.RefWarns => "DOES THE REF WARN ANYBODY BEFORE THE BELL?",
            _ => $"DOES {who} LAND 10 MORE BEFORE THE BELL?",
        };

        private static string[] FlashOptions(FlashKind k, string a, string b) => k switch
        {
            FlashKind.MoreHooks or FlashKind.MoreBody or FlashKind.MoreJabs => new[] { a, b, "LEVEL" },
            FlashKind.NextHaymaker => new[] { a, b, "NOBODY" },
            _ => new[] { "YES", "NO" },
        };

        /// <summary>
        /// The bookie's question for now, or null: <paramref name="sims"/> copies from the snapshot to the bell, every
        /// candidate measured from the lock; asked only when no answer is close to certain (most open first, a touch of variety).
        /// </summary>
        public static FlashQuestion PickFlash(FightSpec spec, PunchMatch live, int sims, int lockSeconds, FlashKind? avoid, int salt)
        {
            if (live.IsOver || live.Phase != PunchPhase.Fighting) return null;
            int lockTick = live.Tick + lockSeconds * live.Config.TickRate;
            int roundEndTick = live.Tick + (live.Config.RoundTicks - live.RoundTick);
            if (roundEndTick - lockTick < 20 * live.Config.TickRate) return null; // too little left to be worth asking
            byte[] state = Snapshot(live);
            int round = live.Round;
            var cands = Candidates();
            var tally = new int[cands.Length][];
            for (int c = 0; c < cands.Length; c++) tally[c] = new int[3];
            var outcomes = new int[sims][];
            Parallel.For(0, sims, i =>
            {
                PunchMatch m = Play(spec, state, salt * 31337 + i * 7907 + 5, x => x.Round != round || x.Phase != PunchPhase.Fighting);
                var o = new int[cands.Length];
                for (int c = 0; c < cands.Length; c++) o[c] = FlashOutcome(cands[c].kind, cands[c].fighter, round, lockTick, m.Events);
                outcomes[i] = o;
            });
            foreach (int[] o in outcomes) for (int c = 0; c < cands.Length; c++) tally[c][o[c]]++;

            string a = live.Fighters[0].Name.ToUpperInvariant(), b = live.Fighters[1].Name.ToUpperInvariant();
            var rng = new PunchRandom(spec.Seed ^ (round * 7349) ^ salt);
            FlashQuestion best = null;
            float bestScore = float.MaxValue;
            for (int c = 0; c < cands.Length; c++)
            {
                (FlashKind kind, int fighter) = cands[c];
                if (avoid == kind) continue;
                string[] opts = FlashOptions(kind, a, b);
                int n = opts.Length;
                var prob = new float[n];
                float max = 0f;
                for (int o = 0; o < n; o++) { prob[o] = (tally[c][o] + 0.5f) / (sims + 0.5f * n); max = MathF.Max(max, prob[o]); }
                if (max > 0.85f) continue; // close to certain: not a question
                float score = max + rng.NextFloat() * 0.12f;
                if (score >= bestScore) continue;
                bestScore = score;
                var pays = new long[n];
                for (int o = 0; o < n; o++) pays[o] = (long)MathF.Round(FlashBase * MathF.Min(OddsFor(prob[o]), 20f));
                best = new FlashQuestion
                {
                    Kind = kind, Fighter = fighter, Round = round, PricedTick = live.Tick, LockTick = lockTick,
                    Text = FlashText(kind, fighter == 1 ? b : a), Options = opts, Prob = prob, Pays = pays,
                };
            }
            return best;
        }
    }

    /// <summary>One spectator's bets on one fight: the slip, the window, and settling (bets and flash answers).</summary>
    public sealed class PunchBook
    {
        public readonly List<PunchBet> Bets = new List<PunchBet>();
        public readonly List<FlashQuestion> Flashes = new List<FlashQuestion>();

        /// <summary>Bets go on before the first bell and between rounds; never while they're punching.</summary>
        public static bool Open(PunchMatch m) => !m.IsOver && (m.Phase == PunchPhase.BetweenRounds || (m.Tick == 0 && m.Round == 1));

        /// <summary>Places a bet at the board's price; null and a reason if it can't go on.</summary>
        public PunchBet Place(PunchWallet w, PunchMatch m, PunchBoard board, BetMarket market, int option, long stake, out string why)
        {
            why = null;
            if (board == null) { why = "THE BOOK ISN'T OPEN YET"; return null; }
            if (!Open(m)) { why = "BETS CLOSE AT THE BELL"; return null; }
            if (market == BetMarket.Flash) { why = "ANSWER THE BOOKIE INSTEAD"; return null; }
            if (stake < PunchWallet.MinBet) { why = $"MINIMUM BET {PunchWallet.MinBet}"; return null; }
            if (stake > w.Chips) { why = "NOT ENOUGH CHIPS"; return null; }
            float[] odds = board.Odds[(int)market];
            if (option < 0 || option >= odds.Length) { why = "NO SUCH BET"; return null; }
            // In the break after round r, rounds 1..r are gone; before the first bell, none.
            int gone = m.Phase == PunchPhase.BetweenRounds ? m.Round : 0;
            if (market == BetMarket.Round && option < gone) { why = "THAT ROUND'S GONE"; return null; }
            w.Chips -= stake; w.Bets++; w.Wagered += stake;
            var bet = new PunchBet { Market = market, Option = option, Stake = stake, Odds = odds[option], PlacedRound = m.Round, Label = board.Labels[(int)market][option] };
            Bets.Add(bet);
            return bet;
        }

        public bool AnswerFlash(PunchMatch m, FlashQuestion q, int option)
        {
            if (q == null || q.Settled || q.Answer >= 0 || option < 0 || option >= q.Options.Length || m.Tick >= q.LockTick) return false;
            q.Answer = option;
            return true;
        }

        /// <summary>Settles what can be settled now: flash questions whose round is over, and every bet once the fight ends. Returns chips paid.</summary>
        public long Settle(PunchWallet w, PunchMatch m)
        {
            long paid = 0;
            foreach (FlashQuestion q in Flashes)
            {
                if (q.Settled || (m.Round == q.Round && !m.IsOver && m.Phase == PunchPhase.Fighting)) continue;
                q.Result = PunchOdds.FlashOutcome(q.Kind, q.Fighter, q.Round, q.LockTick, m.Events);
                if (q.Answer < 0) continue;
                w.FlashAnswered++;
                if (q.Answer != q.Result) continue;
                w.FlashRight++;
                long win = q.Pays[q.Answer];
                w.Chips += win; w.Returned += win; paid += win;
            }
            if (!m.IsOver || m.Result == null) return paid;
            foreach (PunchBet b in Bets)
            {
                if (b.Status != BetStatus.Open) continue;
                int o = PunchOdds.Option(b.Market, m.Result, m.RoundsTotal);
                if (o < 0) { b.Status = BetStatus.Void; b.Payout = b.Stake; }
                else if (o == b.Option) { b.Status = BetStatus.Won; b.Payout = (long)MathF.Floor(b.Stake * b.Odds); w.BetsWon++; w.BiggestWin = Math.Max(w.BiggestWin, b.Payout - b.Stake); }
                else { b.Status = BetStatus.Lost; b.Payout = 0; }
                w.Chips += b.Payout; w.Returned += b.Payout; paid += b.Payout;
            }
            return paid;
        }
    }
}

namespace Coachbots.Punch
{
    /// <summary>
    /// What the betting screens talk to: offline, a local desk over the AI card (PunchLocalDesk); online, the server's
    /// book for a live fight (the client's PunchOnlineDesk). The UI never knows which.
    /// </summary>
    public interface IPunchBetDesk
    {
        /// <summary>The current prices, or null while they're being worked out.</summary>
        PunchBoard Board { get; }
        /// <summary>The bookie's open question (answer it before LockTick), or null.</summary>
        FlashQuestion Flash { get; }
        /// <summary>Flash questions already settled this fight, newest last.</summary>
        IReadOnlyList<FlashQuestion> PastFlashes { get; }
        IReadOnlyList<PunchBet> Bets { get; }
        long Chips { get; }
        PunchWallet Wallet { get; }
        /// <summary>Bets can go on now (before the bell, between rounds).</summary>
        bool CanBet { get; }
        /// <summary>Places a bet; null when it went on, else the reason it didn't (shown to the player).</summary>
        string Place(BetMarket market, int option, long stake);
        /// <summary>Answers the open flash question; false if it's locked or already answered.</summary>
        bool Answer(int option);
    }
}
