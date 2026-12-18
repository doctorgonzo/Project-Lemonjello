using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Salvo;
using Coachbots.Salvo.Samples;

namespace Coachbots.Dev
{
    /// <summary>SALVO step 2: computer gunners, the volley loop, rounds, money and the shop.</summary>
    public static class SalvoSeriesChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== SALVO series, shop and gunners");
            ShopChecks(check);
            MoneyAndRoundChecks(check);
            ViewChecks(check);
            ErrorChecks(check);
            SandboxChecks(check);
            SampleChecks(check);
        }

        // ------------------------------------------------------------ helpers

        private sealed class Skipper : ISalvoGunner
        {
            public void OnRoundStart(SalvoRoundInfo info) { }
            public SalvoOrder OnVolley(ISalvoView view) => SalvoOrder.Skip;
        }

        private sealed class Recorder : ISalvoGunner
        {
            public readonly List<ISalvoView> Views = new List<ISalvoView>();
            public SalvoRoundInfo Info;
            public void OnRoundStart(SalvoRoundInfo info) => Info = info;
            public SalvoOrder OnVolley(ISalvoView view) { Views.Add(view); return SalvoOrder.Shot(view.Me.X < 1200 ? 45f : 135f, 40f); }
        }

        private sealed class Thrower : ISalvoGunner, ISalvoShopper
        {
            public void OnRoundStart(SalvoRoundInfo info) => throw new InvalidOperationException("start boom");
            public SalvoOrder OnVolley(ISalvoView view) => throw new InvalidOperationException("volley boom");
            public void OnShop(ISalvoShop shop) => throw new InvalidOperationException("shop boom");
        }

        private static SalvoPlayer Human(string name, int team = -1) => new SalvoPlayer { Name = name, Team = team };
        private static SalvoPlayer Cpu(string name, ISalvoGunner g, int team = -1) => new SalvoPlayer { Name = name, Team = team, Gunner = g };

        private static IEnumerable<SalvoSeriesEvent> Of(SalvoSeries s, SalvoSeriesEventType t) => s.Events.Where(e => e.Type == t);

        /// <summary>Ends the current round with player `killer` knocking out `victim` (who had `hp` left).</summary>
        private static void Knockout(SalvoSeries s, int killer, int victim, float hp)
        {
            SalvoCannon v = s.Match.Cannons[victim];
            v.Health = hp;
            s.Match.Detonate(killer, SalvoItem.Basic, -1, v.Centre, victim);
            while (s.Phase == SalvoSeriesPhase.Playing) s.PlayVolley(new SalvoOrder[s.Players.Count]);
        }

        // ------------------------------------------------------------ shop

        private static void ShopChecks(Action<string, bool> check)
        {
            var cfg = new SalvoConfig();
            var s = new SalvoSeries(cfg, 1, new[] { Human("A"), Human("B") });
            SalvoPlayer a = s.Players[0];
            check("everyone starts with $1,000 and the shop open", a.Money == 1000 && s.Players[1].Money == 1000 && s.Phase == SalvoSeriesPhase.Shop);
            check("the basic shell isn't for sale", !s.Buy(0, SalvoItem.Basic));
            check("buying a heavy shell costs $600", s.Buy(0, SalvoItem.Heavy) && a.Money == 400 && a.Count(SalvoItem.Heavy) == 1);
            check("can't buy what you can't afford (nuke with $400)", !s.Buy(0, SalvoItem.Nuke) && a.Money == 400);
            check("a $300 parachute", s.Buy(0, SalvoItem.Parachute) && a.Money == 100 && a.Count(SalvoItem.Parachute) == 1);
            SalvoPlayer b = s.Players[1];
            b.Money = 5000;
            check("light shield then heavy shield: both allowed (upgrade)", s.Buy(1, SalvoItem.LightShield) && b.PendingShield == 30f && s.Buy(1, SalvoItem.HeavyShield) && b.PendingShield == 60f);
            check("no buying a light shield over a heavy one", !s.Buy(1, SalvoItem.LightShield) && b.Money == 5000 - 700 - 1400);
            b.Money = 100000;
            int bought = 0;
            while (s.Buy(1, SalvoItem.Digout)) bought++;
            check($"stacks are capped at {cfg.MaxStack}", bought == cfg.MaxStack);
            s.Buy(1, SalvoItem.RepairKit);

            s.StartRound();
            SalvoCannon ca = s.Match.Cannons[0], cb = s.Match.Cannons[1];
            check("bought items move onto the cannon for the round",
                ca.Count(SalvoItem.Heavy) == 1 && ca.Parachutes == 1 && cb.Shield == 60f && cb.Count(SalvoItem.Digout) == cfg.MaxStack && a.Count(SalvoItem.Heavy) == 0);
            check("the shop is closed during the round", !s.Buy(0, SalvoItem.Parachute) && s.Phase == SalvoSeriesPhase.Playing);
            var orders = new SalvoOrder[2];
            orders[1] = SalvoOrder.Use(SalvoItem.RepairKit);
            s.PlayVolley(orders);
            Knockout(s, 1, 0, 5f);
            check("unused items come back after the round; used ones and shields don't",
                b.Count(SalvoItem.Digout) == cfg.MaxStack && b.Count(SalvoItem.RepairKit) == 0 && b.PendingShield == 0f && a.Count(SalvoItem.Heavy) == 1);
        }

        // ------------------------------------------------------------ money, rounds, series

        private static void MoneyAndRoundChecks(Action<string, bool> check)
        {
            var cfg = new SalvoConfig { BestOf = 3 };
            var s = new SalvoSeries(cfg, 2, new[] { Human("A"), Human("B") });
            s.StartRound();
            Knockout(s, 0, 1, 25f);
            SalvoSeriesEvent ea = Of(s, SalvoSeriesEventType.Earned).Single(e => e.Player == 0);
            check($"earnings: 25 damage x $10 + $500 kill + $300 survival ({ea.Text})", ea.Amount == 1050 && s.Players[0].Money == 2050);
            check("the knocked-out cannon earns nothing", s.Players[1].Money == 1000);
            check("round 1 to A; the shop reopens for round 2", s.Players[0].Wins == 1 && s.Phase == SalvoSeriesPhase.Shop && s.Round == 2);
            int seed1 = Of(s, SalvoSeriesEventType.RoundStarted).Single().Amount;
            s.StartRound();
            int seed2 = Of(s, SalvoSeriesEventType.RoundStarted).Last().Amount;
            check("each round gets a fresh map", seed1 != seed2);
            check("cannons start each round at full health", s.Match.Cannons.All(c => c.Health == 100f && c.Alive));
            Knockout(s, 0, 1, 10f);
            check("best of 3: two wins end the series", s.Over && s.WinnerTeam == 0 && s.Round == 2 && Of(s, SalvoSeriesEventType.SeriesOver).Count() == 1);
            bool threw = false;
            try { s.StartRound(); } catch (InvalidOperationException) { threw = true; }
            check("no rounds after the series", threw);

            var d = new SalvoSeries(new SalvoConfig { WindMin = 0, WindMax = 0 }, 3, new[] { Human("A"), Human("B") });
            d.StartRound();
            d.Match.Cannons[0].Health = 1f; d.Match.Cannons[1].Health = 1f;
            d.Match.Detonate(0, SalvoItem.Basic, -1, d.Match.Cannons[1].Centre, 1);
            d.Match.Detonate(1, SalvoItem.Basic, -1, d.Match.Cannons[0].Centre, 0);
            d.PlayVolley(new SalvoOrder[2]);
            check("best of 1 with a drawn round: the series is drawn", d.Over && d.WinnerTeam == -1 && Of(d, SalvoSeriesEventType.RoundDrawn).Count() == 1);

            var t = new SalvoSeries(new SalvoConfig(), 4, new[] { Human("A", 0), Human("B", 1), Human("C", 0), Human("D", 1) });
            t.StartRound();
            t.Match.Cannons[1].Health = 1f;
            t.Match.Detonate(2, SalvoItem.Basic, -1, t.Match.Cannons[1].Centre, 1);
            t.Match.Cannons[3].Health = 1f;
            t.Match.Detonate(0, SalvoItem.Basic, -1, t.Match.Cannons[3].Centre, 3);
            t.PlayVolley(new SalvoOrder[4]);
            check("teams: both team-0 players get the round win", t.Over && t.WinnerTeam == 0 && t.Players[0].Wins == 1 && t.Players[2].Wins == 1 && t.Players[1].Wins == 0);
        }

        // ------------------------------------------------------------ what gunners see

        private static void ViewChecks(Action<string, bool> check)
        {
            var rec = new Recorder();
            var s = new SalvoSeries(new SalvoConfig(), 5, new[] { Cpu("rec", rec), Human("B"), Human("C") });
            s.Buy(0, SalvoItem.DirtBall);
            s.StartRound();
            check("OnRoundStart gets its index, team, map size and every cannon",
                rec.Info != null && rec.Info.Me == 0 && rec.Info.Cannons.Count == 3 && rec.Info.MapWidth == 2400f && rec.Info.TurnLimit == 50);
            float wind = s.Match.Wind;
            s.PlayVolley();
            ISalvoView v = rec.Views[0];
            check("the view shows wind, terrain, cannons and its own inventory",
                v.Wind == wind && v.Terrain.Count == 2400 && v.Cannons.Count == 3 && v.Me.Index == 0 && v.Count(SalvoItem.DirtBall) == 1 && v.Count(SalvoItem.Basic) > 1000 && v.Turn == 1);
            check("terrain in the view matches HeightAt", Math.Abs(v.HeightAt(1000.4f) - v.Terrain[1000]) < 1e-6f);
            SalvoEvent blast = s.Match.Events.First(e => e.Type == SalvoEventType.Blast && e.Source == 0);
            s.PlayVolley();
            ISalvoView v2 = rec.Views[1];
            check("the next view reports where its shot came down",
                v.MyShots.Count == 0 && v2.MyShots.Count == 1 && v2.MyShots[0].Outcome == SalvoShotOutcome.Landed && v2.MyShots[0].Landing.Equals(blast.Position)
                && v2.MyShots[0].Order.Power == 40f && v2.MyShots[0].Wind == wind && v2.Turn == 2);
            check("views are snapshots (the first one still shows turn 1 and no shots)", v.Turn == 1 && v.MyShots.Count == 0);
            check("humans who send nothing skip", s.Match.Events.Count(e => e.Type == SalvoEventType.Skipped) == 4);

            var hs = new SalvoSeries(new SalvoConfig(), 5, new[] { Human("A"), Human("B") });
            hs.StartRound();
            hs.PlayVolley(new[] { SalvoOrder.Shot(80f, 30f), SalvoOrder.Skip });
            check("a human's order is fired as given", hs.Match.Events.Count(e => e.Type == SalvoEventType.Launched && e.Cannon == 0) == 1 && hs.LastOrders[0].Power == 30f);

            var cl = new SalvoSeries(new SalvoConfig(), 6, new[] { Human("A"), Human("B") });
            cl.Buy(0, SalvoItem.Cluster);
            cl.StartRound();
            float cx = cl.Match.Cannons[0].X;
            cl.PlayVolley(new[] { SalvoOrder.Shot(cx < 1200 ? 60f : 120f, 55f, SalvoItem.Cluster), SalvoOrder.Skip });
            SalvoShotReport cr = cl.ShotsOf(0).Single();
            SalvoEvent firstBomb = cl.Match.Events.First(e => e.Type == SalvoEventType.Blast);
            check("a cluster's report is one shot, landing where its first bomblet hit", cr.Outcome == SalvoShotOutcome.Landed && cr.Landing.Equals(firstBomb.Position));
        }

        // ------------------------------------------------------------ misbehaving gunners

        private static void ErrorChecks(Action<string, bool> check)
        {
            var s = new SalvoSeries(new SalvoConfig(), 7, new[] { Cpu("thrower", new Thrower()), Cpu("rec", new Recorder()) });
            s.RunComputerShopping();
            s.StartRound();
            s.PlayVolley();
            var errs = Of(s, SalvoSeriesEventType.GunnerError).Select(e => e.Text).ToList();
            check($"a throwing gunner is reported for shop, round start and volley ({errs.Count})",
                errs.Count == 3 && errs[0].StartsWith("OnShop") && errs[1].StartsWith("OnRoundStart") && errs[2].StartsWith("OnVolley") && errs.All(e => e.Contains("boom")));
            check("its cannon skips; the others still fire",
                s.Match.Events.Count(e => e.Type == SalvoEventType.Skipped && e.Cannon == 0) == 1 && s.Match.Events.Count(e => e.Type == SalvoEventType.Launched && e.Cannon == 1) == 1);
        }

        // ------------------------------------------------------------ sandbox

        private const string GoodGunner = @"
using System.Collections.Generic;
using Coachbots.Api;

public class Lobber : ISalvoGunner, ISalvoShopper
{
    private float _power = 50f;
    public void OnRoundStart(SalvoRoundInfo info) { _power = 50f; }
    public void OnShop(ISalvoShop shop) { shop.Buy(SalvoItem.Parachute); }
    public SalvoOrder OnVolley(ISalvoView view)
    {
        float best = float.MaxValue; float tx = 0f;
        foreach (SalvoCannonView c in view.Cannons)
            if (c.Alive && c.Team != view.Me.Team && System.Math.Abs(c.X - view.Me.X) < best) { best = System.Math.Abs(c.X - view.Me.X); tx = c.X; }
        if (view.MyShots.Count > 0)
        {
            SalvoShotReport last = view.MyShots[view.MyShots.Count - 1];
            float miss = System.Math.Abs(last.Landing.X - view.Me.X) - best;
            _power -= miss * 0.02f;
        }
        return SalvoOrder.Shot(tx > view.Me.X ? 50f : 130f, _power);
    }
}";

        private const string LoopGunner = @"
using Coachbots.Api;
public class Spinner : ISalvoGunner
{
    public void OnRoundStart(SalvoRoundInfo info) { }
    public SalvoOrder OnVolley(ISalvoView view) { long n = 0; while (true) n++; }
}";

        private const string SneakyGunner = @"
using Coachbots.Api;
public class Sneaky : ISalvoGunner
{
    public void OnRoundStart(SalvoRoundInfo info) { System.IO.File.WriteAllText(""x"", ""y""); }
    public SalvoOrder OnVolley(ISalvoView view) => SalvoOrder.Skip;
}";

        private static void SandboxChecks(Action<string, bool> check)
        {
            const string iface = "Coachbots.Api.ISalvoGunner";
            CompileResult good = BotCompiler.Compile(GoodGunner, mainInterface: iface);
            check("a gunner compiles in the sandbox" + (good.Success ? "" : ": " + string.Join("; ", good.Errors)), good.Success && good.BotTypeName == "Lobber");
            CompileResult asBot = BotCompiler.Compile(GoodGunner);
            check("the arena compiler still wants an IBot", !asBot.Success && asBot.Errors.Any(e => e.Contains("IBot")));
            CompileResult sneaky = BotCompiler.Compile(SneakyGunner, mainInterface: iface);
            check("gunners get the same sandbox (no files)", !sneaky.Success && sneaky.Errors.Any(e => e.Contains("isn't available")));
            if (!good.Success) return;

            var cfg = new SalvoConfig();
            SalvoLoadedGunner lg = SalvoLoadedGunner.Load(good.Assembly, good.BotTypeName).WithBudgets(cfg);
            var s = new SalvoSeries(cfg, 8, new[] { Cpu("lob", lg.Create()), Cpu("skip", new Skipper()) });
            s.RunComputerShopping();
            s.StartRound();
            for (int i = 0; i < 3; i++) s.PlayVolley();
            check("a sandboxed gunner shops and fires", s.Events.Any(e => e.Type == SalvoSeriesEventType.Bought && e.Player == 0)
                && s.Match.Events.Count(e => e.Type == SalvoEventType.Launched && e.Cannon == 0) == 3 && !Of(s, SalvoSeriesEventType.GunnerError).Any());

            CompileResult loop = BotCompiler.Compile(LoopGunner, mainInterface: iface);
            SalvoLoadedGunner ll = SalvoLoadedGunner.Load(loop.Assembly, loop.BotTypeName).WithBudgets(cfg);
            var ls = new SalvoSeries(cfg, 9, new[] { Cpu("spin", ll.Create()), Cpu("rec", new Recorder()) });
            ls.StartRound();
            var sw = Stopwatch.StartNew();
            ls.PlayVolley();
            sw.Stop();
            SalvoSeriesEvent err = Of(ls, SalvoSeriesEventType.GunnerError).SingleOrDefault();
            check($"an endless loop runs out of budget and skips the volley ({sw.ElapsedMilliseconds} ms)",
                err != null && err.Text.Contains("budget") && ls.Match.Events.Any(e => e.Type == SalvoEventType.Skipped && e.Cannon == 0) && sw.ElapsedMilliseconds < 2000);
        }

        // ------------------------------------------------------------ sample gunners

        private static SalvoSeries SampleSeries(int seed, int bestOf, List<double> volleyMs = null)
        {
            var players = new[]
            {
                Cpu("Bracketer", new Bracketer()), Cpu("Bombardier", new Bombardier()), Cpu("Mole", new Mole()), Cpu("Bracketer 2", new Bracketer()),
            };
            var s = new SalvoSeries(new SalvoConfig { BestOf = bestOf }, seed, players);
            while (!s.Over)
            {
                if (s.Phase == SalvoSeriesPhase.Shop) { s.RunComputerShopping(); s.StartRound(); }
                while (s.Phase == SalvoSeriesPhase.Playing)
                {
                    var sw = Stopwatch.StartNew();
                    s.PlayVolley();
                    volleyMs?.Add(sw.Elapsed.TotalMilliseconds);
                }
            }
            return s;
        }

        private static void SampleChecks(Action<string, bool> check)
        {
            int bracketWins = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                var s = new SalvoSeries(new SalvoConfig { BestOf = 3 }, seed, new[] { Cpu("Bracketer", new Bracketer()), Cpu("Skipper", new Skipper()) });
                s.RunToEnd();
                if (s.WinnerTeam == 0) bracketWins++;
            }
            check($"the Bracketer beats a gunner that never fires ({bracketWins}/5 series)", bracketWins == 5);

            int hard = 0, easy = 0, duels = 24;
            for (int seed = 1; seed <= duels; seed++)
            {
                string kind = SalvoSampleGunners.Names[seed % 3];
                var s = new SalvoSeries(new SalvoConfig { BestOf = 1 }, 900 + seed, new[]
                {
                    Cpu("Hard", SalvoSampleGunners.Make(kind, SalvoSkill.Hard)), Cpu("Easy", SalvoSampleGunners.Make(kind, SalvoSkill.Easy)),
                });
                s.RunToEnd();
                if (s.WinnerTeam == 0) hard++; else if (s.WinnerTeam == 1) easy++;
            }
            check($"hard gunners beat easy ones ({hard} to {easy} in {duels} duels)", hard >= easy * 2 && hard > duels / 2);
            foreach (SalvoSkill k in new[] { SalvoSkill.Easy, SalvoSkill.Normal, SalvoSkill.Hard })
            {
                int shots = 0, hits = 0;
                for (int seed = 1; seed <= 12; seed++)
                {
                    var s = new SalvoSeries(new SalvoConfig { BestOf = 1 }, 500 + seed, SalvoSampleGunners.Deal(3, new Random(seed)).Select(x => Cpu(x.Title, SalvoSampleGunners.Make(x.Sample, k))).ToArray());
                    s.RunToEnd();
                    shots += s.Players.Sum(p => p.Shots); hits += s.Players.Sum(p => p.Hits);
                }
                Console.WriteLine($"   {k}: {100f * hits / shots:0}% of shots hurt someone, {shots / 36f:0.0} shots a cannon a round");
            }

            var ms = new List<double>();
            int limitRounds = 0, rounds = 0, turns = 0, buried = 0, nukes = 0, dirt = 0;
            bool allOver = true, shopped = true, errors = false;
            for (int seed = 1; seed <= 6; seed++)
            {
                SalvoSeries s = SampleSeries(seed, 5, ms);
                if (!s.Over) allOver = false;
                if (Of(s, SalvoSeriesEventType.GunnerError).Any()) errors = true;
                for (int p = 0; p < 4; p++) if (!s.Events.Any(e => e.Type == SalvoSeriesEventType.Bought && e.Player == p)) shopped = false;
                rounds += s.Events.Count(e => e.Type == SalvoSeriesEventType.RoundStarted);
                if (seed <= 2)
                {
                    Console.WriteLine($"   seed {seed}: {Of(s, SalvoSeriesEventType.SeriesOver).Single().Text} after {s.Round} rounds; money "
                        + string.Join(", ", s.Players.Select(p => $"{p.Name} ${p.Money} ({p.Wins}w)")));
                }
                // Only the last match is kept, so count what we can from the series log and that match.
                nukes += s.Events.Count(e => e.Type == SalvoSeriesEventType.Bought && e.Item == SalvoItem.Nuke);
                dirt += s.Events.Count(e => e.Type == SalvoSeriesEventType.Bought && e.Item == SalvoItem.DirtBall);
                limitRounds += s.RoundResults.Count(r => r.Reason == "turn limit");
                turns += s.RoundResults.Sum(r => r.Turns);
                buried += s.Match.Events.Count(e => e.Type == SalvoEventType.Buried);
            }
            check($"6 four-gunner series (best of 5) all finish; most rounds end before the turn limit ({rounds} rounds, avg {turns / (float)rounds:0.0} volleys, {limitRounds} by the limit)", allOver && limitRounds * 3 <= rounds);
            check("every sample gunner shops", shopped);
            check($"samples buy their specialties (nukes {nukes}, dirt balls {dirt})", nukes > 0 && dirt > 0);
            check("no sample gunner errors", !errors);
            Console.WriteLine($"   {ms.Count} volleys with 4 gunners thinking: avg {ms.Average():0.00} ms, max {ms.Max():0.00} ms; buried events in last rounds: {buried}");
            check("a volley including gunner thinking stays well under 50 ms (max under 25)", ms.Max() < 25.0);

            ulong h1 = SampleSeries(21, 3).StateHash(), h2 = SampleSeries(21, 3).StateHash(), h3 = SampleSeries(22, 3).StateHash();
            check("series StateHash is equal across two runs and differs by seed", h1 == h2 && h1 != h3);
        }

        // ------------------------------------------------------------ narrated headless series

        public static void Play(int seed, int bestOf)
        {
            Console.WriteLine($"== SALVO series, seed {seed}, best of {bestOf}: Bracketer, Bombardier, Mole, Bracketer 2");
            var players = new[]
            {
                Cpu("Bracketer", new Bracketer()), Cpu("Bombardier", new Bombardier()), Cpu("Mole", new Mole()), Cpu("Bracketer 2", new Bracketer()),
            };
            var s = new SalvoSeries(new SalvoConfig { BestOf = bestOf }, seed, players);
            int shown = 0;
            void Flush() { for (; shown < s.Events.Count; shown++) Console.WriteLine("   " + s.Events[shown]); }
            var keep = new HashSet<SalvoEventType>
            {
                SalvoEventType.Buried, SalvoEventType.DugOut, SalvoEventType.CannonOut, SalvoEventType.ShieldBroken, SalvoEventType.Fell,
                SalvoEventType.Repaired, SalvoEventType.Smothered, SalvoEventType.RoundOver,
            };
            while (!s.Over)
            {
                if (s.Phase == SalvoSeriesPhase.Shop) { s.RunComputerShopping(); Flush(); s.StartRound(); Flush(); }
                Console.WriteLine("   positions: " + string.Join("  ", s.Match.Cannons.Select(c => $"{c.Name} x{c.X:0}")));
                while (s.Phase == SalvoSeriesPhase.Playing)
                {
                    int first = s.Match.Events.Count;
                    float wind = s.Match.Wind;
                    s.PlayVolley();
                    SalvoMatch m = s.Match;
                    var hits = m.Events.Skip(first).Where(e => e.Type == SalvoEventType.Damage).GroupBy(e => e.Cannon)
                        .Select(g => $"{m.Cannons[g.Key].Name} -{g.Sum(e => e.Value + e.Value2):0}");
                    Console.WriteLine($"   volley {m.Events[first].Turn,2} wind {wind,5:+0.0;-0.0}: " + string.Join(", ", s.LastOrders.Select((o, i) => $"{m.Cannons[i].Name[0]}{(m.Cannons[i].Name.EndsWith("2") ? "2" : "")} {o}"))
                        + (hits.Any() ? "  |  " + string.Join(", ", hits) : ""));
                    foreach (SalvoEvent e in m.Events.Skip(first).Where(e => keep.Contains(e.Type))) Console.WriteLine("        " + e);
                }
                Flush();
            }
            Console.WriteLine("   final money: " + string.Join(", ", s.Players.Select(p => $"{p.Name} ${p.Money}")));
        }
    }
}
