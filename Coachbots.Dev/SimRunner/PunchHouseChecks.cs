using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch! phase 12: the crowd. Big moments swing the house (a full swing happens in some fights, not most), surges
    /// settle back, the house can turn angry at missed fouls, stalling and bad calls (all of it reachable, a full turn
    /// rare in a clean fight), and the lift for the fighter with the house behind him is small.
    /// </summary>
    internal static class PunchHouseChecks
    {
        private sealed class Watch
        {
            public float MaxSupport, MaxAngry, MaxDull, MaxRefAnger;
            public int Surges, Turns, FullSwings;
            public bool InSwing;
            public List<float> SettleGaps = new List<float>();
            public int SurgeEndedAt = -1;
        }

        private static FightSpec Spec(int seed, PunchConfig cfg = null)
        {
            var pool = new List<PunchStyle> { PunchStyle.Standard };
            pool.AddRange(PunchOpponents.Ladder());
            PunchStyle a = pool[seed % pool.Count], b = pool[(seed * 7 + 3) % pool.Count];
            if (b.Id == a.Id) b = pool[(seed + 1) % pool.Count];
            return new FightSpec { Config = cfg ?? new PunchConfig(), Seed = seed, Names = new[] { a.Name, b.Name }, Styles = new[] { a, b }, Ref = PunchReferee.KindFor(seed), Cpu = new[] { true, true } };
        }

        private static (PunchMatch m, Watch w) Fight(FightSpec spec, Action<PunchMatch> orders = null)
        {
            var w = new Watch();
            int wasSide = -1;
            PunchMatch m = PunchOdds.Play(spec, null, 0, x =>
            {
                orders?.Invoke(x);
                PunchCrowd c = x.Crowd;
                float top = MathF.Max(c.Support[0], c.Support[1]);
                w.MaxSupport = MathF.Max(w.MaxSupport, top);
                w.MaxAngry = MathF.Max(w.MaxAngry, c.Angry);
                w.MaxDull = MathF.Max(w.MaxDull, c.Dull);
                w.MaxRefAnger = MathF.Max(w.MaxRefAnger, c.RefAnger);
                if (top >= 0.8f && !w.InSwing) { w.FullSwings++; w.InSwing = true; }
                else if (top < 0.6f) w.InSwing = false;
                if (wasSide >= 0 && c.SurgeSide < 0) w.SurgeEndedAt = x.Tick;
                wasSide = c.SurgeSide;
                // 30 s after a surge ends (and no new one): how far from its base the house still is.
                if (w.SurgeEndedAt >= 0 && c.SurgeSide < 0 && x.Tick - w.SurgeEndedAt == 30 * x.Config.TickRate)
                    w.SettleGaps.Add(MathF.Max(MathF.Abs(c.Support[0] - c.Base[0]), MathF.Abs(c.Support[1] - c.Base[1])));
                return false;
            });
            w.Surges = m.Crowd.Surges; w.Turns = m.Crowd.Turns;
            w.MaxAngry = MathF.Max(w.MaxAngry, m.Crowd.Angry);
            return (m, w);
        }

        /// <summary>`SimRunner punch-p12 [fights]`: the crowd over a batch of fights.</summary>
        public static int Probe(string[] args)
        {
            if (args.Length > 1 && args[1] == "dirty")
            {
                for (int i = 1; i <= 4; i++)
                {
                    FightSpec s = Spec(100 + i); s.Ref = RefKind.LetsThemFight; s.Cpu = new[] { false, false };
                    var (m, w) = Fight(s, x => { if (x.Tick == 0) for (int f = 0; f < 2; f++) x.GiveOrders(f, new PunchOrders { Dirty = DirtyLevel.Dirty, Aggression = Aggression.Pressure, Range = RangePref.Inside }, out _); });
                    int fouls = m.Events.Count(e => e.Type == PunchEventType.Foul), seen = m.Events.Count(e => e.Type == PunchEventType.FoulSeen);
                    Console.WriteLine($"fight {i}: fouls {fouls}, seen {seen}, ended {m.Result.Ending} r{m.Result.Round}, angriest {w.MaxAngry:P0}, ref {w.MaxRefAnger:P0}");
                }
                return 0;
            }
            if (args.Length > 1 && args[1] == "kos")
            {
                // How fights end: `punch-p12 kos [fights]`, computer corners on both sides, every style pairing in turn.
                int k = args.Length > 2 ? int.Parse(args[2]) : 120;
                // Then any PunchConfig field=value, e.g. DamageScale=0.2 RestHealth=8.
                PunchConfig Cfg()
                {
                    var c = new PunchConfig();
                    foreach (string a in args.Skip(3))
                    {
                        string[] kv = a.Split('=');
                        var fi = typeof(PunchConfig).GetField(kv[0]);
                        fi.SetValue(c, Convert.ChangeType(kv[1], fi.FieldType, System.Globalization.CultureInfo.InvariantCulture));
                    }
                    return c;
                }
                var ms = Enumerable.Range(1, k).AsParallel().Select(i => Fight(Spec(i, Cfg())).m).ToList();
                foreach (var g in ms.GroupBy(m => m.Result.Ending).OrderByDescending(g => g.Count()))
                    Console.WriteLine($"   {g.Key,-18} {g.Count(),4}  {100.0 * g.Count() / k,5:0.0}%");
                var downs = ms.Select(m => m.Events.Count(e => e.Type == PunchEventType.Knockdown)).ToList();
                Console.WriteLine($"   knockdowns a fight {downs.Average():0.00}; fights with one or more {downs.Count(d => d > 0)} of {k}");
                Console.WriteLine($"   STOPPAGES {100.0 * ms.Count(m => m.Result.Ending == FightEnding.KnockOut || m.Result.Ending == FightEnding.TechnicalKnockOut) / k:0}%, avg end round {ms.Average(m => m.Result.Round):0.0}");
                Console.WriteLine($"   loser's health at the end: avg {ms.Where(m => m.Result.Winner >= 0).Average(m => m.Fighters[1 - m.Result.Winner].Health):0.0}");
                return 0;
            }
            int n = args.Length > 1 ? int.Parse(args[1]) : 60;
            var all = Enumerable.Range(1, n).Select(i => Fight(Spec(i)).w).ToList();
            Console.WriteLine($"{n} fights: full swing in {all.Count(w => w.FullSwings > 0)}, surges/fight {all.Average(w => w.Surges):0.0}, max support avg {all.Average(w => w.MaxSupport):P0}");
            Console.WriteLine($"   turned (75%+ angry) in {all.Count(w => w.Turns > 0)}, angry 50%+ in {all.Count(w => w.MaxAngry > 0.5f)}, slow handclap in {all.Count(w => w.MaxDull > 0.5f)}, ref booed 50%+ in {all.Count(w => w.MaxRefAnger > 0.5f)}");
            var gaps = all.SelectMany(w => w.SettleGaps).ToList();
            if (gaps.Count > 0) Console.WriteLine($"   settle gap 30 s after: avg {gaps.Average():0.00}, max {gaps.Max():0.00} ({gaps.Count})");
            return 0;
        }

        public static void Run(Action<string, bool> check)
        {
            const int n = 60;
            var all = Enumerable.Range(1, n).Select(i => Fight(Spec(i))).ToList();
            var ws = all.Select(x => x.w).ToList();

            // Deterministic: the same fight twice, the same crowd.
            var again = Fight(Spec(5));
            check($"deterministic: the same fight gives the same crowd ({again.m.Crowd.Support[0]:0.000}/{again.m.Crowd.Support[1]:0.000})",
                again.m.Crowd.Support[0] == all[4].m.Crowd.Support[0] && again.m.Crowd.Support[1] == all[4].m.Crowd.Support[1] && again.m.Crowd.Surges == all[4].m.Crowd.Surges);

            int swings = ws.Count(w => w.FullSwings > 0);
            // Heavy hands (2026-12-17) mean a knockdown in most fights, and a knockdown brings the house to its feet: so most fights, not all.
            check($"a full swing (80%+ of the house behind one man) happens in many fights, not all: {swings} of {n}", swings >= n / 10 && swings <= n * 9 / 10);
            double surges = ws.Average(w => w.Surges);
            check($"the house moves: {surges:0.0} surges a fight", surges >= 2.0 && surges <= 40);

            var gaps = ws.SelectMany(w => w.SettleGaps).ToList();
            check($"surges settle: 30 s after one ends the house is within 0.1 of where it sits ({(gaps.Count > 0 ? gaps.Max() : 0):0.00} at worst, {gaps.Count} seen)", gaps.Count > 5 && gaps.Max() < 0.1f);

            int turned = ws.Count(w => w.Turns > 0);
            check($"a whole-house turn is rare in ordinary fights: {turned} of {n}", turned <= n / 6);

            // Missed fouls: two dirty fighters and a ref who lets them fight.
            int dirtyTurns = 0; float dirtyAngry = 0f;
            for (int i = 1; i <= 16; i++)
            {
                FightSpec s = Spec(100 + i); s.Ref = RefKind.LetsThemFight; s.Cpu = new[] { false, false };
                var (m, w) = Fight(s, x => { if (x.Tick == 0) for (int f = 0; f < 2; f++) { var o = new PunchOrders { Dirty = DirtyLevel.Dirty, Aggression = Aggression.Pressure, Range = RangePref.Inside }; x.GiveOrders(f, o, out _); } });
                if (w.Turns > 0) dirtyTurns++;
                dirtyAngry = MathF.Max(dirtyAngry, w.MaxAngry);
            }
            check($"fouls the ref misses can turn the whole house: {dirtyTurns} of 16 dirty fights (angriest {dirtyAngry:P0})", dirtyTurns >= 1);

            // Stalling: nobody wants it.
            float dull = 0f, stallAngry = 0f;
            for (int i = 1; i <= 6; i++)
            {
                FightSpec s = Spec(200 + i); s.Cpu = new[] { false, false };
                var (m, w) = Fight(s, x => { if (x.Tick == 0) for (int f = 0; f < 2; f++) x.GiveOrders(f, new PunchOrders { Aggression = Aggression.Survive, Range = RangePref.Outside, Guard = Guard.High }, out _); });
                dull = MathF.Max(dull, w.MaxDull); stallAngry = MathF.Max(stallAngry, w.MaxAngry);
            }
            check($"stalling gets the slow handclap, then boos (bored {dull:P0}, booing {stallAngry:P0})", dull > 0.8f && stallAngry > 0.3f);

            // Bad calls: a robbery turns the house.
            bool robbed = false;
            foreach (var (m, w) in all) if (m.Result.Ending == FightEnding.Decision && PunchCrowd.Robbery(m)) { robbed = true; if (m.Crowd.RefAnger < 0.99f) robbed = false; break; }
            check("a robbery on the cards turns the house on the ref", robbed || !all.Any(x => x.m.Result.Ending == FightEnding.Decision && PunchCrowd.Robbery(x.m)));

            // The lift is small: the same fights with the crowd as pure spectacle.
            var off = new PunchConfig { CrowdLift = 0f };
            int moved = 0, total = 0;
            int winsOn = 0, winsOff = 0;
            for (int i = 1; i <= 240; i++)
            {
                PunchMatch on = PunchOdds.Play(Spec(i), null, 0);
                PunchMatch spec = PunchOdds.Play(Spec(i, off), null, 0);
                total++;
                if (on.Result.Winner != spec.Result.Winner) moved++;
                if (on.Result.Winner == 0) winsOn++;
                if (spec.Result.Winner == 0) winsOff++;
            }
            check($"the lift is small: red wins {winsOn} of {total} with it, {winsOff} without ({moved} results changed)", Math.Abs(winsOn - winsOff) <= total / 16);

            // Snapshots carry the crowd.
            FightSpec sp = Spec(9);
            PunchMatch mid = PunchOdds.Play(sp, null, 0, x => x.Round == 2 && x.RoundTick == 600);
            byte[] snap = PunchOdds.Snapshot(mid);
            PunchMatch copy = PunchOdds.Play(sp, snap, 0, x => true);
            check($"a snapshot carries the crowd ({copy.Crowd.Support[0]:0.000} = {mid.Crowd.Support[0]:0.000})",
                copy.Crowd.Support[0] == mid.Crowd.Support[0] && copy.Crowd.Anger[1] == mid.Crowd.Anger[1] && copy.Crowd.SurgeTicks == mid.Crowd.SurgeTicks);
        }
    }
}
