using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;
using Coachbots.Tutorial;

namespace Coachbots.Dev
{
    /// <summary>The arena tutorial: every lesson played through, so the script can't break without a check failing.</summary>
    public static class TutorialChecks
    {
        private static IBot Opp(string n) => n switch { "Brawler" => new Brawler(), "Skirmisher" => new Skirmisher(), "Dart" => new Dart(), "Titan" => new Titan(), "Sniper" => new Sniper(), _ => (IBot)new PracticeTarget() };

        /// <summary>Dev tool: how the rookie and its two coached versions do against each sample, per arena and seed.</summary>
        public static void Scout(string[] args)
        {
            int seeds = args.Length > 1 && int.TryParse(args[1], out int n) ? n : 12;
            string only = args.Length > 2 ? args[2] : null;
            string[] opps = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };
            Func<IBot>[] mine = { () => new Rookie(), () => new RookieMoving(), () => new RookieCover() };
            for (int a = 0; a < ArenaLayouts.All.Count; a++)
            foreach (string o in opps)
            {
                if (only != null && o != only) continue;
                int[] wins = new int[3];
                var good = new List<string>();
                for (int seed = 1; seed <= seeds; seed++)
                {
                    var res = new (int w, float t, float hp, int ducks)[3];
                    for (int v = 0; v < 3; v++)
                    {
                        var m = new Match(TutorialRules.Config(a), seed, mine[v](), Opp(o), "Rookie", o);
                        m.RunToEnd();
                        res[v] = (m.Result.Winner, m.Result.Seconds, m.Robots[0].Integrity, m.Events.Count(e => e.Type == SimEventType.SittingDuck && e.Robot == 0));
                        if (m.Result.Winner == 0) wins[v]++;
                    }
                    if (res[0].w == 1 && res[1].w == 0 && res[2].w == 0)
                        good.Add($"{seed}(lose {res[0].t:0}s ducks {res[0].ducks} | move {res[1].t:0}s {res[1].hp * 100:0}% | cover {res[2].t:0}s {res[2].hp * 100:0}%)");
                }
                Console.WriteLine($"{ArenaLayouts.All[a].Name,-12} vs {o,-10}: rookie {wins[0]}/{seeds}  moving {wins[1]}/{seeds}  cover {wins[2]}/{seeds}   usable: {string.Join(" ", good.Take(6))}");
            }
        }

        private static TutorLesson Make(int index, int variant, int seed, int arena) => index switch
        {
            0 => TutorialScript.Basics(seed, arena), 1 => TutorialScript.RealFight(seed, arena), 2 => TutorialScript.Rematch(variant, seed, arena),
            3 => TutorialScript.Power(seed, arena), 4 => TutorialScript.Tricks(seed, arena), _ => TutorialScript.Zone(seed, arena),
        };

        /// <summary>Everything wrong with one played-through lesson (empty: it plays as scripted).</summary>
        private static List<string> Problems(int index, TutorialRun run)
        {
            var p = new List<string>(run.Problems);
            Match m = run.Match;
            if (!m.IsOver) p.Add("the match never ended");
            if (!run.AllShown) p.Add($"only {run.Next} of {run.Lesson.Steps.Length} steps were shown");
            if (m.IsOver && m.Result.Winner != run.Lesson.Winner) p.Add($"winner {m.Result.Winner}, expected {run.Lesson.Winner}");
            if (index == 1 && !m.Events.Any(e => e.Type == SimEventType.SittingDuck && e.Robot == 0)) p.Add("the rookie never became a sitting duck");
            if (index == 2 && run.SplitTick < 0) p.Add("the paths never split");
            if (index == 2 && run.Ghost.DeathTick < 0) p.Add("the ghost didn't die");
            if (index == 4 && !m.Events.Any(e => e.Type == SimEventType.MineTriggered && e.Robot == 1)) p.Add("no mine went off under the enemy");
            if (index == 5 && !m.Result.ByZone) p.Add("not a zone win");
            return p;
        }

        /// <summary>Dev tool: plays one lesson and prints when each step showed and how it ended.</summary>
        public static void Trace(string[] args)
        {
            int only = args.Length > 1 && int.TryParse(args[1], out int o) ? o : -1;
            for (int index = 0; index < TutorialScript.LessonCount; index++)
            {
                if (only >= 0 && index != only) continue;
                foreach (int v in TutorialScript.Lesson(index, 1).Variants)
                {
                    TutorLesson lesson = TutorialScript.Lesson(index, v);
                    var run = new TutorialRun(lesson, v);
                    float lowest = 1f;
                    run.PlayThrough(r => lowest = MathF.Min(lowest, r.Mine.Integrity));
                    Match m = run.Match;
                    Console.WriteLine($"{lesson.Name} variant {v}: {(m.IsOver ? $"winner {m.Result.Winner} ({m.Result.Reason}) at {m.Result.Seconds:0.0}s" : "NOT OVER")}  you {run.Mine.Integrity * 100:0}% (lowest {lowest * 100:0}%) energy {run.Mine.Energy:0}  foe {run.Theirs.Integrity * 100:0}%");
                    for (int i = 0; i < run.ShownAt.Count; i++) Console.WriteLine($"     {run.ShownAt[i],6:0.0}s  {lesson.Steps[i].Wait,-8} {lesson.Steps[i].Title ?? "(caption)"}{(lesson.Steps[i].Wait == TutorWait.Button ? " [" + lesson.Steps[i].Button + "]" : "")}");
                    foreach (SimEvent e in m.Events)
                        if (e.Type == SimEventType.SittingDuck || e.Type == SimEventType.MineTriggered || e.Type == SimEventType.MineDropped || e.Type == SimEventType.DroneSpawned || e.Type == SimEventType.AbilityUsed || e.Type == SimEventType.RepairStarted || e.Type == SimEventType.PartDestroyed)
                            Console.WriteLine($"       · {e.Tick * lesson.Config.Dt,6:0.0}s {e.Type} robot {e.Robot} {e.Part}");
                    if (run.Ghost != null) Console.WriteLine($"       ghost: died tick {run.Ghost.DeathTick} ({run.Ghost.DeathTick * lesson.Config.Dt:0.0}s), split tick {run.SplitTick} ({run.SplitTick * lesson.Config.Dt:0.0}s)");
                    foreach (string pr in Problems(index, run)) Console.WriteLine("     !! " + pr);
                }
            }
        }

        /// <summary>Dev tool: which seeds and arenas play a lesson as scripted, for every variant it is played with.</summary>
        public static void SeedScout(string[] args)
        {
            int index = int.Parse(args[1]);
            int seeds = args.Length > 2 && int.TryParse(args[2], out int n) ? n : 20;
            for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
            {
                var good = new List<string>();
                for (int seed = 1; seed <= seeds; seed++)
                {
                    bool ok = true;
                    string note = "";
                    foreach (int v in Make(index, 1, seed, arena).Variants)
                    {
                        var run = new TutorialRun(Make(index, v, seed, arena), v);
                        float lowest = 1f;
                        run.PlayThrough(r => lowest = MathF.Min(lowest, r.Mine.Integrity));
                        if (Problems(index, run).Count > 0) { ok = false; break; }
                        note += $" v{v}:{run.Match.Result.Seconds:0}s/{run.Mine.Integrity * 100:0}%/low{lowest * 100:0}";
                    }
                    if (ok) good.Add($"{seed}[{note.Trim()}]");
                }
                Console.WriteLine($"{ArenaLayouts.All[arena].Name,-12}: {string.Join("  ", good)}");
            }
        }

        /// <summary>The checks: every lesson, with every robot it is played with, plays out as the script says.</summary>
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== arena tutorial");
            for (int index = 0; index < TutorialScript.LessonCount; index++)
            {
                foreach (int v in TutorialScript.Lesson(index, TutorialScript.Moving).Variants)
                {
                    TutorLesson lesson = TutorialScript.Lesson(index, v);
                    var run = new TutorialRun(lesson, v);
                    run.PlayThrough();
                    List<string> p = Problems(index, run);
                    check($"TUTORIAL {lesson.Name} ({TutorialScript.NoteNames[v].ToLowerInvariant()}{(v == 0 ? "rookie" : "")}) plays as scripted{(p.Count > 0 ? ": " + string.Join("; ", p) : "")}", p.Count == 0);
                    // Same answers, same match: a lesson replays exactly (the rematch's ghost relies on it).
                    if (index == TutorialScript.RealFightLesson)
                    {
                        var again = new TutorialRun(lesson, v);
                        again.PlayThrough();
                        check("TUTORIAL a lesson replays exactly", again.Match.StateHash() == run.Match.StateHash());
                    }
                }
            }

            // Lesson 1 can't be lost: the target never wins, even if the player sits on a card for ages (the match is
            // paused then) or never presses anything the bar asks for before the target is out.
            var idle = new TutorialRun(TutorialScript.Basics(), 0);
            int guard = idle.Lesson.Config.MaxTicks + 10;
            while (guard-- > 0 && !idle.Match.IsOver) { if (idle.Waiting) { if (idle.Current.Wait == TutorWait.Continue) idle.Continue(); else break; } else idle.Step(); }
            check("TUTORIAL lesson 1 waits at the first button until it's pressed", idle.Waiting && idle.Current.Wait == TutorWait.Button && !idle.Match.IsOver);
            check("TUTORIAL lesson 1: Rookie is untouched while waiting", idle.Mine.Integrity > 0.95f);

            // The wrong button does nothing; the asked-for one moves on.
            check("TUTORIAL the wrong button is ignored", !idle.Press(OrderButton.Timid) && idle.Waiting);
            check("TUTORIAL the asked-for button moves on", idle.Press(OrderButton.Aggressive) && !idle.Waiting);

            // The tutorial ignores the settings in force: a wild local setting doesn't change a lesson.
            ArenaConfig plain = TutorialScript.RealFight().Config;
            check("TUTORIAL lessons use the built-in settings", plain.MaxMatchSeconds == Coachbots.Settings.GameSettings.Bare(() => new ArenaConfig()).MaxMatchSeconds && !plain.ZoneEnabled && plain.DroneCount == 0);
        }
    }
}
