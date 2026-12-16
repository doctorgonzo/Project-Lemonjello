using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Checks for the engine-free parts behind the viewer's before/after tools:
    /// the code-changes line diff, and running a ghost (previous-version) match interleaved with the live one.
    /// </summary>
    public static class ViewerLogicChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Code-changes diff");
            DiffChecks(check);
            Console.WriteLine("== Ghost replay");
            GhostChecks(check);
        }

        // ------------------------------------------------------------ diff

        private static void DiffChecks(Action<string, bool> check)
        {
            string[] a = { "a", "b", "c", "d" };
            check("identical text: every line unchanged", LineDiff.Compute(a, a).All(o => o.Kind == LineDiff.Kind.Same));

            var ins = LineDiff.Compute(a, new[] { "a", "b", "X", "c", "d" });
            check("one inserted line shows as one added line", Count(ins, LineDiff.Kind.Added) == 1 && Count(ins, LineDiff.Kind.Removed) == 0
                && ins.Single(o => o.Kind == LineDiff.Kind.Added).New == 2);

            var del = LineDiff.Compute(a, new[] { "a", "c", "d" });
            check("one deleted line shows as one removed line", Count(del, LineDiff.Kind.Removed) == 1 && Count(del, LineDiff.Kind.Added) == 0
                && del.Single(o => o.Kind == LineDiff.Kind.Removed).Old == 1);

            var chg = LineDiff.Compute(a, new[] { "a", "B", "c", "d" });
            check("one edited line shows as one removed + one added", Count(chg, LineDiff.Kind.Removed) == 1 && Count(chg, LineDiff.Kind.Added) == 1);

            check("trailing whitespace and CRLF don't count as changes",
                LineDiff.Compute(LineDiff.Lines("x;\r\n  y;  \r\nz"), LineDiff.Lines("x;\n  y;\nz")).All(o => o.Kind == LineDiff.Kind.Same));

            check("empty old text: everything added", LineDiff.Compute(new[] { "" }, new[] { "", "p", "q" }).Count(o => o.Kind == LineDiff.Kind.Added) == 2);

            // Fuzz: the diff must rebuild both texts exactly and be minimal (changes = n + m - 2 * LCS).
            var rng = new Random(42);
            bool rebuilds = true, minimal = true;
            for (int t = 0; t < 400; t++)
            {
                string[] x = RandomLines(rng), y = Mutate(rng, x);
                var ops = LineDiff.Compute(x, y);
                var oldBack = ops.Where(o => o.Kind != LineDiff.Kind.Added).Select(o => x[o.Old]).ToArray();
                var newBack = ops.Where(o => o.Kind != LineDiff.Kind.Removed).Select(o => y[o.New]).ToArray();
                if (!oldBack.SequenceEqual(x) || !newBack.SequenceEqual(y)) rebuilds = false;
                if (ops.Any(o => o.Kind == LineDiff.Kind.Same && x[o.Old] != y[o.New])) rebuilds = false;
                int changes = ops.Count(o => o.Kind != LineDiff.Kind.Same);
                if (changes != x.Length + y.Length - 2 * Lcs(x, y)) minimal = false;
            }
            check("400 random edits: diff rebuilds both versions exactly", rebuilds);
            check("400 random edits: diff is minimal", minimal);

            // A real-size case: a sample bot against a lightly edited copy.
            string[] src = LineDiff.Lines(BotSources.Sample("Brawler"));
            var edited = src.ToList();
            edited.Insert(40, "            // coached: circle instead of charging");
            edited[60] = edited[60] + " // tweaked";
            edited.RemoveAt(80);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var real = LineDiff.Compute(src, edited.ToArray());
            sw.Stop();
            check($"sample bot ({src.Length} lines) with 3 edits: +2 -2 lines in {sw.ElapsedMilliseconds}ms",
                Count(real, LineDiff.Kind.Added) == 2 && Count(real, LineDiff.Kind.Removed) == 2 && sw.ElapsedMilliseconds < 200);
        }

        private static int Count(List<LineDiff.Op> ops, LineDiff.Kind k) => ops.Count(o => o.Kind == k);

        private static string[] RandomLines(Random rng)
        {
            int n = rng.Next(0, 25);
            var l = new string[n];
            for (int i = 0; i < n; i++) l[i] = "L" + rng.Next(0, 8); // few distinct lines → lots of repeats
            return l;
        }

        private static string[] Mutate(Random rng, string[] x)
        {
            var l = x.ToList();
            int edits = rng.Next(0, 8);
            for (int e = 0; e < edits; e++)
            {
                int op = rng.Next(3);
                if (op == 0 || l.Count == 0) l.Insert(rng.Next(l.Count + 1), "N" + rng.Next(0, 8));
                else if (op == 1) l.RemoveAt(rng.Next(l.Count));
                else l[rng.Next(l.Count)] = "M" + rng.Next(0, 8);
            }
            return l.ToArray();
        }

        private static int Lcs(string[] a, string[] b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = a[i - 1] == b[j - 1] ? d[i - 1, j - 1] + 1 : Math.Max(d[i - 1, j], d[i, j - 1]);
            return d[a.Length, b.Length];
        }

        // ------------------------------------------------------------ ghost

        /// <summary>
        /// The viewer steps the live match and the ghost (previous version) match on the same thread, a few
        /// ticks of each per frame. AI-written bots keep their operation budget in static fields of their own
        /// assembly, and the opponent in both matches is the same assembly, so interleaving must not let one
        /// match's budget leak into the other. Each interleaved match must match its solo run tick for tick.
        /// </summary>
        private static void GhostChecks(Action<string, bool> check)
        {
            LoadedBot brawlerAi = Load("Brawler"), skirmAi = Load("Skirmisher");
            if (brawlerAi == null || skirmAi == null) { check("sample bots compile in the sandbox for the ghost check", false); return; }

            foreach (int seed in new[] { 3, 11 })
            {
                // Live: AI-compiled Brawler vs AI-compiled Skirmisher. Ghost: built-in Brawler vs the same Skirmisher assembly.
                Func<Match> live = () => new Match(new ArenaConfig(), seed, brawlerAi.Create(), skirmAi.Create());
                Func<Match> ghost = () => new Match(new ArenaConfig(), seed, new Coachbots.Bots.Samples.Brawler(), skirmAi.Create());

                List<string> liveSolo = Trace(live()), ghostSolo = Trace(ghost());

                Match l = live(), g = ghost();
                var liveMixed = new List<string>(); var ghostMixed = new List<string>();
                var rng = new Random(seed);
                while (!l.IsOver || !g.IsOver)
                {
                    // Uneven slices, like frames with different time left over.
                    for (int i = rng.Next(1, 5); i > 0 && !l.IsOver; i--) { l.Step(); liveMixed.Add(State(l)); }
                    for (int i = rng.Next(1, 40); i > 0 && !g.IsOver; i--) { g.Step(); ghostMixed.Add(State(g)); }
                }
                check($"seed {seed}: live match unchanged by a ghost running alongside ({liveSolo.Count} ticks)", liveSolo.SequenceEqual(liveMixed));
                check($"seed {seed}: ghost match identical to running it alone ({ghostSolo.Count} ticks)", ghostSolo.SequenceEqual(ghostMixed));
                bool noOverruns = l.Robots.All(r => r.BudgetOverruns == 0) && g.Robots.All(r => r.BudgetOverruns == 0);
                check($"seed {seed}: no budget overruns in either match", noOverruns);
            }
        }

        private static LoadedBot Load(string name)
        {
            CompileResult cr = BotCompiler.Compile(BotSources.Sample(name));
            return cr.Success ? LoadedBot.Load(cr.Assembly, cr.BotTypeName) : null;
        }

        private static List<string> Trace(Match m)
        {
            var t = new List<string>();
            while (!m.IsOver) { m.Step(); t.Add(State(m)); }
            return t;
        }

        private static string State(Match m)
        {
            Robot a = m.Robots[0], b = m.Robots[1];
            return $"{m.Tick}|{a.Position.X:R},{a.Position.Y:R},{a.Heading:R},{a.Integrity:R}|{b.Position.X:R},{b.Position.Y:R},{b.Heading:R},{b.Integrity:R}";
        }
    }
}
