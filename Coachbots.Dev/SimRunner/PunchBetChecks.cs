using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch! phase 11: spectator betting with play money. Prices come from playing the fight out many times, so they're
    /// honest (the favourite wins about as often as the board says), the house keeps its small margin, every market
    /// settles right for every way a fight can end, flash questions are never close to certain, and betting never
    /// changes the fight.
    /// </summary>
    internal static class PunchBetChecks
    {
        private static FightSpec Spec(int seed, string a = null, string b = null)
        {
            var ladder = PunchOpponents.Ladder();
            PunchStyle sa = a != null ? PunchOpponents.ById(a) : ladder[seed % ladder.Count];
            PunchStyle sb = b != null ? PunchOpponents.ById(b) : ladder[(seed * 7 + 3) % ladder.Count];
            if (sb.Id == sa.Id) sb = PunchStyle.Standard;
            return new FightSpec { Seed = seed, Names = new[] { sa.Name, sb.Name }, Styles = new[] { sa, sb }, Ref = PunchReferee.KindFor(seed), Cpu = new[] { true, true } };
        }

        /// <summary>`SimRunner punch-p11 [fights] [sims]`: how honest the pre-fight board is, by price bucket.</summary>
        public static int Calibration(string[] args)
        {
            if (args.Length > 1 && args[1] == "hurt")
            {
                foreach (bool cpu in new[] { true, false })
                {
                    FightSpec spec = Spec(77);
                    spec.Cpu = new[] { cpu, cpu };
                    PunchMatch f = spec.Build();
                    var cs = new[] { new PunchCpuCorner(0, spec.Styles[0], 3), new PunchCpuCorner(1, spec.Styles[1], 4) };
                    for (int i = 0; i < 2; i++) f.GiveOrders(i, cs[i].PlanFor(f, 1, out _), out _);
                    while (!f.IsOver && f.Phase == PunchPhase.Fighting) { for (int i = 0; i < 2; i++) cs[i].During(f, out _); f.Step(); }
                    Console.WriteLine($"cpu={cpu} {spec.Names[0]} vs {spec.Names[1]}: after r1 health {f.Fighters[0].Health:0}/{f.Fighters[1].Health:0} orders1 {f.Fighters[1].Orders}");
                    foreach (float h in new[] { 1f, 0.5f, 0.3f, 0.12f })
                    {
                        PunchMatch g = PunchOdds.Play(spec, PunchOdds.Snapshot(f), 0, x => true); // a copy at this moment
                        g.Fighters[1].Health = h * g.Config.MaxHealth;
                        PunchBoard b = PunchOdds.Price(spec, PunchOdds.Snapshot(g), 200, 9, g);
                        Console.WriteLine($"   blue at {h:P0} health: blue wins {b.Prob[0][1]:P0}, red {b.Prob[0][0]:P0}, KO/TKO {b.Prob[1][0]:P0}");
                    }
                }
                return 0;
            }
            int fights = args.Length > 1 ? int.Parse(args[1]) : 200, sims = args.Length > 2 ? int.Parse(args[2]) : 80;
            var buckets = new (int n, int won, double p)[5];
            double ll = 0; int drawsReal = 0; double drawP = 0;
            for (int s = 1; s <= fights; s++)
            {
                FightSpec spec = Spec(s * 131);
                PunchBoard b = PunchOdds.Price(spec, null, sims, s);
                PunchMatch real = PunchOdds.Play(spec, null, 0);
                int won = PunchOdds.WinnerOption(real.Result);
                if (won == 2) drawsReal++;
                drawP += b.Prob[0][2];
                for (int f = 0; f < 2; f++)
                {
                    float p = b.Prob[0][f];
                    int k = Math.Clamp((int)(p * 5), 0, 4);
                    buckets[k].n++; buckets[k].p += p; if (won == f) buckets[k].won++;
                }
                if (won >= 0) ll += Math.Log(Math.Max(0.001, b.Prob[0][won]));
            }
            for (int k = 0; k < 5; k++)
                if (buckets[k].n > 0) Console.WriteLine($"   priced {k * 20}-{k * 20 + 20}%: {buckets[k].n,4} sides, average price {buckets[k].p / buckets[k].n:P0}, won {buckets[k].won / (float)buckets[k].n:P0}");
            Console.WriteLine($"   draws: priced {drawP / fights:P1}, happened {drawsReal / (float)fights:P1}; mean log-likelihood {ll / fights:0.000} (a coin: {Math.Log(0.5):0.000})");
            return 0;
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: spectator betting (phase 11) ===");

            // Speed and determinism: the pre-fight board (400 sims) in time for the walk to the ring, and the same on every run.
            var sw = Stopwatch.StartNew();
            PunchBoard first = PunchOdds.Price(Spec(11), null, 400, 1);
            double secs = sw.Elapsed.TotalSeconds;
            PunchBoard again = PunchOdds.Price(Spec(11), null, 400, 1);
            bool same = Enumerable.Range(0, 3).All(k => first.Counts[k].SequenceEqual(again.Counts[k]));
            check($"the pre-fight board: 400 fights played out in {secs:0.0} s, the same counts every time", same && secs < 30);
            float sumP = Enumerable.Range(0, 3).Select(k => first.Prob[k].Sum()).Max(), minP = Enumerable.Range(0, 3).Select(k => first.Prob[k].Sum()).Min();
            check($"each market's chances add up to one ({minP:0.000}-{sumP:0.000})", MathF.Abs(sumP - 1f) < 0.01f && MathF.Abs(minP - 1f) < 0.01f);

            // Honest prices: over many real fights, the favourite wins about as often as the board says.
            int fights = 48;
            double favP = 0, favWon = 0;
            int hiN = 0, hiWon = 0, loN = 0, loWon = 0;
            double blindStake = 0, blindBack = 0;
            var boards = new List<(FightSpec spec, PunchBoard board, PunchMatch real)>();
            for (int s = 1; s <= fights; s++)
            {
                FightSpec spec = Spec(s * 131);
                PunchBoard b = PunchOdds.Price(spec, null, 160, s);
                PunchMatch real = PunchOdds.Play(spec, null, 0);
                boards.Add((spec, b, real));
                float[] p = b.Prob[(int)BetMarket.Winner];
                int fav = p[0] >= p[1] ? 0 : 1;
                favP += p[fav];
                int won = PunchOdds.WinnerOption(real.Result);
                if (won == fav) favWon++;
                for (int f = 0; f < 2; f++)
                {
                    if (p[f] >= 0.6f) { hiN++; if (won == f) hiWon++; }
                    else if (p[f] <= 0.4f) { loN++; if (won == f) loWon++; }
                }
                // A blind bettor: a chip on each winner option, weighted by its chance (the house's cut is what comes back short).
                for (int o = 0; o < 3; o++) { blindStake += p[o]; if (o == won) blindBack += p[o] * b.Odds[0][o]; }
            }
            favP /= fights; favWon /= fights;
            float hi = hiWon / (float)Math.Max(1, hiN), lo = loWon / (float)Math.Max(1, loN);
            check($"honest prices: favourites priced at {favP:P0} won {favWon:P0} of {fights} real fights", MathF.Abs((float)(favP - favWon)) < 0.15f);
            check($"the board knows something: sides priced 60%+ won {hi:P0} ({hiN}), sides priced 40% or less won {lo:P0} ({loN})", hi > lo + 0.15f);
            double ret = blindBack / blindStake;
            check($"the house keeps its margin: betting by the board's own chances returns {ret:P1} of the stake", ret > 0.85 && ret < 0.99);

            Settling(check, boards);
            Window(check);
            Flash(check);
            Untouched(check);
            WalletChecks(check);
        }

        private static void Settling(Action<string, bool> check, List<(FightSpec spec, PunchBoard board, PunchMatch real)> boards)
        {
            // Every market on every fight: exactly the option that happened wins, at the board's price.
            int right = 0, total = 0;
            foreach (var (spec, board, real) in boards)
            {
                var w = new PunchWallet { Chips = 1_000_000 };
                var book = new PunchBook();
                var fresh = spec.Build();
                for (int k = 0; k < 3; k++)
                    for (int o = 0; o < board.Odds[k].Length; o++)
                        book.Place(w, fresh, board, (BetMarket)k, o, 100, out _);
                long before = w.Chips;
                book.Settle(w, real);
                bool ok = true;
                foreach (PunchBet b in book.Bets)
                {
                    int want = PunchOdds.Option(b.Market, real.Result, real.RoundsTotal);
                    BetStatus expect = want < 0 ? BetStatus.Void : want == b.Option ? BetStatus.Won : BetStatus.Lost;
                    long pay = expect == BetStatus.Won ? (long)MathF.Floor(100 * b.Odds) : expect == BetStatus.Void ? 100 : 0;
                    ok &= b.Status == expect && b.Payout == pay;
                }
                ok &= w.Chips - before == book.Bets.Sum(b => b.Payout);
                total++; if (ok) right++;
            }
            check($"every market settles right ({right}/{total} fights, every option of winner, method and round)", right == total);

            // The rare endings: a DQ, a no contest and a technical decision each settle their markets right.
            var endings = new Dictionary<FightEnding, PunchMatch>();
            for (int s = 1; s <= 400 && endings.Count < 3; s++)
            {
                var spec = Spec(s);
                var dirty = new PunchOrders { Dirty = DirtyLevel.Dirty, Foul = s % 2 == 0 ? FoulKind.Headbutt : FoulKind.Any, Range = RangePref.Inside, Head = HeadMove.Weave };
                var m = spec.Build();
                m.GiveOrders(0, dirty, out _); m.GiveOrders(1, dirty.Clone(), out _);
                while (!m.IsOver) { if (m.Phase == PunchPhase.BetweenRounds) m.StartNextRound(); else m.Step(); }
                FightEnding e = m.Result.Ending;
                if ((e == FightEnding.Disqualification || e == FightEnding.NoContest || e == FightEnding.TechnicalDecision) && !endings.ContainsKey(e)) endings[e] = m;
            }
            bool rare = true;
            foreach (var (e, m) in endings)
            {
                int win = PunchOdds.WinnerOption(m.Result), method = PunchOdds.MethodOption(m.Result), round = PunchOdds.RoundOption(m.Result, m.RoundsTotal);
                rare &= e switch
                {
                    FightEnding.NoContest => win == -1 && method == 2 && round == m.Result.Round - 1,
                    FightEnding.Disqualification => win == m.Result.Winner && method == 2 && round == m.Result.Round - 1,
                    _ => method == 1 && round == m.Result.Round - 1,
                };
            }
            check($"DQ, no contest and technical decision settle right (found: {string.Join(", ", endings.Keys)}; a no contest voids the winner bet)", rare && endings.Count == 3);
        }

        private static void Window(Action<string, bool> check)
        {
            FightSpec spec = Spec(5);
            PunchMatch m = spec.Build();
            PunchBoard b = PunchOdds.Price(spec, null, 40, 2);
            var w = new PunchWallet();
            var book = new PunchBook();
            bool before = book.Place(w, m, b, BetMarket.Winner, 0, 50, out _) != null;
            bool tooBig = book.Place(w, m, b, BetMarket.Winner, 1, 5000, out _) == null;
            bool tooSmall = book.Place(w, m, b, BetMarket.Winner, 1, 5, out _) == null;
            m.Step();
            bool midRound = book.Place(w, m, b, BetMarket.Winner, 1, 50, out _) == null;
            while (m.Phase == PunchPhase.Fighting && !m.IsOver) m.Step();
            bool inBreak = m.IsOver || book.Place(w, m, b, BetMarket.Method, 1, 50, out _) != null;
            bool pastRound = m.IsOver || book.Place(w, m, b, BetMarket.Round, 0, 50, out _) == null;
            check($"the window: bets before the bell ({before}) and in the break ({inBreak}), never mid-round ({midRound}); not more than you have ({tooBig}), not under the minimum ({tooSmall}), not on a round that's gone ({pastRound})",
                before && inBreak && midRound && tooBig && tooSmall && pastRound);
            check($"chips go out as bets go on (1000 → {w.Chips})", w.Chips == 1000 - 50 - (m.IsOver ? 0 : 50));
        }

        private static void Flash(Action<string, bool> check)
        {
            // The bookie asks 30 s into each round; answers lock 10 s later; they count from the lock to the bell.
            int asked = 0, nearCertain = 0, favRight = 0;
            double favP = 0;
            long paid = 0;
            var kinds = new HashSet<FlashKind>();
            bool repeat = false, lockRespected = true;
            for (int s = 1; s <= 24; s++)
            {
                FightSpec spec = Spec(s * 977);
                PunchMatch live = spec.Build();
                var corners = new[] { new PunchCpuCorner(0, spec.Styles[0], s), new PunchCpuCorner(1, spec.Styles[1], s + 1) };
                for (int i = 0; i < 2; i++) live.GiveOrders(i, corners[i].PlanFor(live, 1, out _), out _);
                var w = new PunchWallet();
                var book = new PunchBook();
                FlashKind? last = null;
                while (!live.IsOver)
                {
                    if (live.Phase == PunchPhase.BetweenRounds)
                    {
                        paid += book.Settle(w, live);
                        for (int i = 0; i < 2; i++) live.GiveOrders(i, corners[i].PlanFor(live, live.Round + 1, out _), out _);
                        live.StartNextRound();
                        continue;
                    }
                    if (live.RoundTick == 30 * live.Config.TickRate)
                    {
                        FlashQuestion q = PunchOdds.PickFlash(spec, live, 100, 10, last, s);
                        if (q != null)
                        {
                            asked++;
                            if (q.Prob.Max() > 0.85f) nearCertain++;
                            if (last == q.Kind) repeat = true;
                            last = q.Kind; kinds.Add(q.Kind);
                            int fav = Array.IndexOf(q.Prob, q.Prob.Max());
                            favP += q.Prob[fav];
                            book.Flashes.Add(q);
                            book.AnswerFlash(live, q, fav);
                        }
                    }
                    for (int i = 0; i < 2; i++) corners[i].During(live, out _);
                    live.Step();
                    // Too late to answer once locked.
                    foreach (FlashQuestion q in book.Flashes) if (live.Tick >= q.LockTick && book.AnswerFlash(live, q, 0)) lockRespected = false;
                }
                paid += book.Settle(w, live);
                favRight += book.Flashes.Count(q => q.Answer == q.Result);
            }
            favP /= Math.Max(1, asked);
            float hit = asked > 0 ? favRight / (float)asked : 0f;
            Console.WriteLine($"   {asked} flash questions over 24 fights, {kinds.Count} kinds; the favourite answer was priced at {favP:P0} and came in {hit:P0}; {paid} bonus chips paid");
            check($"the bookie asks (a question most rounds: {asked} in 24 fights) and mixes them up ({kinds.Count} kinds, never the same twice running: {!repeat})", asked >= 40 && kinds.Count >= 4 && !repeat);
            check($"never a sure thing: {nearCertain} questions with an answer over 85% likely", nearCertain == 0);
            check($"flash prices are honest: the favourite answer was priced at {favP:P0} and came in {hit:P0}", MathF.Abs((float)favP - hit) < 0.15f);
            check($"answers lock when the clock says ({lockRespected})", lockRespected);
        }

        private static void Untouched(Action<string, bool> check)
        {
            // A fight priced at every break and quizzed every round ends exactly as the same fight left alone.
            FightSpec spec = Spec(77);
            ulong Run(bool bet)
            {
                PunchMatch m = spec.Build();
                var corners = new[] { new PunchCpuCorner(0, spec.Styles[0], 3), new PunchCpuCorner(1, spec.Styles[1], 4) };
                for (int i = 0; i < 2; i++) m.GiveOrders(i, corners[i].PlanFor(m, 1, out _), out _);
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.BetweenRounds)
                    {
                        if (bet) PunchOdds.Price(spec, PunchOdds.Snapshot(m), 30, m.Round);
                        for (int i = 0; i < 2; i++) m.GiveOrders(i, corners[i].PlanFor(m, m.Round + 1, out _), out _);
                        m.StartNextRound();
                        continue;
                    }
                    if (bet && m.RoundTick == 30 * m.Config.TickRate) PunchOdds.PickFlash(spec, m, 30, 10, null, 1);
                    for (int i = 0; i < 2; i++) corners[i].During(m, out _);
                    m.Step();
                }
                return m.StateHash();
            }
            check("betting never changes the fight (same state hash with and without pricing and flash questions)", Run(false) == Run(true));

            // Live prices move: the same moment, priced as it is and with one man badly hurt going back to the stool (both
            // keeping their orders, so the price shows the damage, not a corner's change of plan).
            spec = new FightSpec { Seed = 77, Names = new[] { "ANN", "BEN" }, Styles = new[] { PunchStyle.Standard, PunchStyle.Standard }, Cpu = new[] { false, false } };
            PunchMatch f = spec.Build();
            PunchBoard asIs = PunchOdds.Price(spec, PunchOdds.Snapshot(f), 160, 9, f);
            f.Fighters[1].Health = 0.3f * f.Config.MaxHealth;
            PunchBoard hurt = PunchOdds.Price(spec, PunchOdds.Snapshot(f), 160, 9, f);
            check($"live prices move with the fight: an even fight, and the same fight with one man starting badly hurt: his chance drops from {asIs.Prob[0][1]:P0} to {hurt.Prob[0][1]:P0} and a first-round finish goes from {asIs.Prob[2][0]:P0} to {hurt.Prob[2][0]:P0}",
                hurt.Prob[0][1] < asIs.Prob[0][1] - 0.15f && hurt.Prob[2][0] > asIs.Prob[2][0]); // the round market: with heavy hands (2026-12-17) nearly every uncoached fight is a stoppage either way
        }

        private static void WalletChecks(Action<string, bool> check)
        {
            var w = new PunchWallet { Chips = 1234, LastTopUp = "2026-12-16", Bets = 7, BetsWon = 3, Wagered = 900, Returned = 810, BiggestWin = 220, FlashAnswered = 5, FlashRight = 2 };
            PunchWallet back = PunchWallet.Load(w.Save());
            check("the wallet survives a restart", back.Chips == 1234 && back.LastTopUp == "2026-12-16" && back.Bets == 7 && back.BetsWon == 3
                && back.Wagered == 900 && back.Returned == 810 && back.BiggestWin == 220 && back.FlashAnswered == 5 && back.FlashRight == 2);
            var broke = new PunchWallet { Chips = 15 };
            bool once = broke.TopUp("2026-12-17") && broke.Chips == PunchWallet.TopUpTo && !broke.TopUp("2026-12-17");
            broke.Chips = 5;
            bool tomorrow = broke.TopUp("2026-12-18");
            var rich = new PunchWallet { Chips = 500 };
            check($"broke gets a top-up to {PunchWallet.TopUpTo} once a day ({once}, next day {tomorrow}), never when you've got chips ({!rich.TopUp("2026-12-17")})", once && tomorrow && !rich.TopUp("2026-12-17"));
        }
    }
}
