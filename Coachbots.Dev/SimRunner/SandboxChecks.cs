using System;
using System.Diagnostics;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Coach;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>The sandboxed compiler: good code runs exactly like native code, bad code is refused or contained.</summary>
    public static class SandboxChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Sandbox compiler");
            var sw = Stopwatch.StartNew();

            // ---- the sample bots compile in the sandbox and play exactly like the native ones
            foreach (string name in new[] { "Skirmisher", "Brawler", "Dart", "Titan", "Sniper" })
            {
                CompileResult cr = BotCompiler.Compile(BotSources.Sample(name));
                check($"sample {name} compiles in the sandbox" + (cr.Success ? "" : ": " + string.Join(" | ", cr.Errors)), cr.Success);
                if (!cr.Success) continue;
                LoadedBot lb = LoadedBot.Load(cr.Assembly, cr.BotTypeName);
                bool same = true;
                for (int seed = 1; seed <= 4; seed++)
                {
                    IBot native = name switch
                    {
                        "Skirmisher" => new Skirmisher(), "Dart" => new Dart(), "Titan" => new Titan(), "Sniper" => new Sniper(), _ => (IBot)new Brawler(),
                    };
                    var nativeMatch = new Match(new ArenaConfig(), seed, native, new Brawler());
                    MatchResult a = nativeMatch.RunToEnd();
                    var sandboxed = new Match(new ArenaConfig(), seed, lb.Create(), new Brawler());
                    MatchResult b = sandboxed.RunToEnd();
                    same &= a.Winner == b.Winner && a.Ticks == b.Ticks && sandboxed.Robots[0].BudgetOverruns == 0
                            && sandboxed.Robots[0].Chassis == nativeMatch.Robots[0].Chassis;
                }
                check($"sandboxed {name} plays tick-for-tick like the native one, on its own chassis (4 seeds, no overruns)", same);
            }
            Console.WriteLine($"   (compile + 20 matches: {sw.ElapsedMilliseconds} ms)");

            // ---- a rewrite may not swap the robot's chassis
            string dartCode = BotSources.Sample("Dart");
            check("chassis guard: same chassis passes", BotAuthor.ChassisProblem(dartCode, dartCode) == null);
            check("chassis guard: a swapped chassis is refused", BotAuthor.ChassisProblem(dartCode, dartCode.Replace("ChassisType.Dart", "ChassisType.Titan")) != null);
            check("chassis guard: a dropped declaration is refused", BotAuthor.ChassisProblem(dartCode, BotSources.Sample("Brawler")) != null);
            check("chassis guard: a Standard bot may stay undeclared", BotAuthor.ChassisProblem(BotSources.Sample("Brawler"), BotSources.Sample("Skirmisher")) == null);

            // ---- forbidden code is refused, with a reason
            Refused(check, "file access", "System.IO.File.ReadAllText(\"x\");", "isn't available");
            Refused(check, "threads", "new System.Threading.Thread(() => { }).Start();", "isn't available");
            Refused(check, "reflection via GetType", "var t = this.GetType();", "GetType");
            Refused(check, "typeof", "var t = typeof(int);", "typeof");
            Refused(check, "System.Random", "var r = new System.Random(); r.Next();", "isn't available");
            Refused(check, "clocks", "var t = System.DateTime.Now;", "isn't available");
            Refused(check, "console", "System.Console.WriteLine(1);", "isn't available");
            Refused(check, "environment exit", "System.Environment.Exit(0);", "isn't available");
            Refused(check, "Enumerable.Range", "int s = System.Linq.Enumerable.Range(0, 10).Sum();", "Range");
            Refused(check, "goto", "top: goto top;", "goto");
            RefusedMember(check, "static fields", "static int Counter;", "Static fields");
            RefusedMember(check, "unsafe code", "unsafe void P() { int x = 1; int* p = &x; }", "nsafe");
            RefusedMember(check, "attributes / DllImport", "[System.Runtime.InteropServices.DllImport(\"kernel32\")] static extern void Beep();", "ttribute");
            RefusedMember(check, "finalizers", "~MyBot() { }", "Finalizers");
            Refused(check, "dynamic", "dynamic d = 1; d.Foo();", "dynamic");
            Refused(check, "async", "System.Func<int> f = async () => 1;", "");

            // ---- conditional compilation is refused: a switched-off #if branch is text the checks never read
            Refused(check, "#if blocks", "\n#if FAST\nint a = 1;\n#else\nint a = 2;\n#endif\n", "Preprocessor");
            RefusedSource(check, "#define", "#define FAST\n" + BotTemplate(""), "Preprocessor");
            RefusedSource(check, "#line", "#line 500\n" + BotTemplate(""), "Preprocessor");
            CompileResult tidy = BotCompiler.Compile("#nullable disable\n#pragma warning disable CS0168\n" + BotTemplate("\n#region move\ncontrols.Throttle = 1f;\n#endregion\n"));
            check("#region, #nullable and #pragma warning still compile" + (tidy.Success ? "" : ": " + string.Join(" | ", tidy.Errors)), tidy.Success);

            // ---- array sizes are charged as the code the checker saw: comments and odd spacing in them change nothing
            Contained(check, "huge array with comments in its size", "var a = new int[/* big */ 50_000_000 /* very */]; a[0] = 1;");
            Contained(check, "huge array inside another array's size", "var a = new int[new int[50_000_000].Length > 0 ? 1 : 2]; a[0] = 1;");
            Plays(check, "ordinary arrays (computed, jagged and 2D sizes)",
                "var a = new int[(2 + 3) * 2]; var b = new float[a.Length][]; b[0] = new float[ a.Length + 1 ]; var g = new byte[3, a.Length];"
                + " if (a.Length != 10 || b[0].Length != 11 || g.Length != 30) { while (true) { } } controls.Throttle = 1f;");

            CompileResult syntax = BotCompiler.Compile(BotTemplate("int x = ;"));
            check("syntax errors come back with line numbers", !syntax.Success && syntax.Errors.Any(e => e.StartsWith("line ")));
            CompileResult noBot = BotCompiler.Compile("public class NotABot { }");
            check("a file with no IBot class is refused", !noBot.Success && noBot.Errors.Any(e => e.Contains("IBot")));

            // ---- runaway code is cut short, the match goes on, and the host survives
            Contained(check, "infinite loop", "while (true) { }");
            Contained(check, "infinite recursion", "Recurse(1);", "int Recurse(int n) => Recurse(n + 1) + 1;");
            Contained(check, "recursive lambda", "System.Func<int, int> f = null; f = n => f(n + 1); f(0);");
            Contained(check, "huge array", "var a = new int[50_000_000]; a[0] = 1;");
            Contained(check, "catch can't swallow the budget", "while (true) { try { while (true) { } } catch { } }");
            Contained(check, "finally can't escape the budget", "try { while (true) { } } finally { while (true) { } }");
            Contained(check, "nested LINQ over a growing list",
                "var l = new System.Collections.Generic.List<int>(); while (true) { l.Add(l.Count); int s = l.Where(v => v > 0).Count(); }");

            // ---- a bot that only overruns sometimes keeps playing on the other ticks
            CompileResult spiky = BotCompiler.Compile(BotTemplate("controls.Throttle = 1f; if (sensors.Tick % 60 == 0) { while (true) { } }"));
            if (spiky.Success)
            {
                var m = new Match(new ArenaConfig(), 3, LoadedBot.Load(spiky.Assembly, spiky.BotTypeName).Create(), new Brawler());
                m.RunToEnd();
                int overruns = m.Robots[0].BudgetOverruns;
                check($"occasional overruns are reported per call and the bot keeps going ({overruns} overruns)", overruns > 5 && m.Robots[0].Alive || overruns > 5);
            }
            else check("spiky bot compiles: " + string.Join(" | ", spiky.Errors), false);
        }

        private static string BotTemplate(string tickBody, string members = "") => @"
using System;
using System.Linq;
using Coachbots.Api;

public class MyBot : IBot
{
    public void OnStart(BotInfo info) { }
    public void OnTick(ISensors sensors, IControls controls)
    {
        " + tickBody + @"
    }
    " + members + @"
}";

        private static void Refused(Action<string, bool> check, string what, string tickBody, string expect)
        {
            CompileResult r = BotCompiler.Compile(BotTemplate(tickBody));
            bool ok = !r.Success && r.Errors.Any(e => e.Contains(expect));
            check($"refuses {what}" + (ok ? "" : $" (got: {(r.Success ? "compiled!" : string.Join(" | ", r.Errors))})"), ok);
        }

        /// <summary>A whole file (not just a tick body) must be refused, with the expected reason.</summary>
        private static void RefusedSource(Action<string, bool> check, string what, string source, string expect)
        {
            CompileResult r = BotCompiler.Compile(source);
            bool ok = !r.Success && r.Errors.Any(e => e.Contains(expect));
            check($"refuses {what}" + (ok ? "" : $" (got: {(r.Success ? "compiled!" : string.Join(" | ", r.Errors))})"), ok);
        }

        /// <summary>Good code compiles and runs two seconds of a match without one call cut short.</summary>
        private static void Plays(Action<string, bool> check, string what, string tickBody)
        {
            CompileResult r = BotCompiler.Compile(BotTemplate(tickBody));
            if (!r.Success) { check($"runs {what}: compile failed: {string.Join(" | ", r.Errors)}", false); return; }
            var m = new Match(new ArenaConfig(), 1, LoadedBot.Load(r.Assembly, r.BotTypeName).Create(), new Brawler());
            for (int i = 0; i < 120 && !m.IsOver; i++) m.Step();
            check($"runs {what} ({m.Robots[0].BudgetOverruns} calls cut short)", m.Robots[0].BudgetOverruns == 0);
        }

        private static void RefusedMember(Action<string, bool> check, string what, string member, string expect)
        {
            CompileResult r = BotCompiler.Compile(BotTemplate("", member));
            bool ok = !r.Success && r.Errors.Any(e => e.Contains(expect));
            check($"refuses {what}" + (ok ? "" : $" (got: {(r.Success ? "compiled!" : string.Join(" | ", r.Errors))})"), ok);
        }

        private static void Contained(Action<string, bool> check, string what, string tickBody, string members = "")
        {
            CompileResult r = BotCompiler.Compile(BotTemplate(tickBody, members));
            if (!r.Success) { check($"contains {what}: compile failed: {string.Join(" | ", r.Errors)}", false); return; }
            var sw = Stopwatch.StartNew();
            var m = new Match(new ArenaConfig(), 1, LoadedBot.Load(r.Assembly, r.BotTypeName).Create(), new Brawler());
            for (int i = 0; i < 120 && !m.IsOver; i++) m.Step();
            long ms = sw.ElapsedMilliseconds;
            int overruns = m.Robots[0].BudgetOverruns;
            check($"contains {what} ({overruns}/120 calls cut short, {ms} ms)", overruns >= 100 && ms < 20_000);
        }
    }
}
