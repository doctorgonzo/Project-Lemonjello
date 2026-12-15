using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Coach;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// One live round of coaching against the real API: Brawler loses to Skirmisher, a coach note
    /// goes to Claude, the rewritten bot replays the same seeds. Run with: SimRunner coach "note"
    /// </summary>
    public static class CoachTrial
    {
        public static async Task<int> Run(string note)
        {
            Console.WriteLine("== Live coaching trial (calls the Claude API)");
            ArenaLayout arena = ArenaLayouts.All[0];
            var cfg = new ArenaConfig(); arena.ApplyTo(cfg);

            var first = new Match(cfg, 7, new Brawler(), new Skirmisher(), "Brawler", "Skirmisher");
            first.RunToEnd();
            Console.WriteLine($"Before: {first.Result.Reason} at {first.Result.Seconds:0.0}s");
            string summary = MatchSummary.Build(first, 0, arena.Name);

            var sw = Stopwatch.StartNew();
            var author = new BotAuthor();
            CoachResult r = await author.RewriteAsync(new CoachRequest
            {
                BotName = "Brawler", Code = BotSources.Sample("Brawler"), MatchSummary = summary, CoachNote = note,
            }, p => Console.WriteLine($"   ... {p} ({sw.Elapsed.TotalSeconds:0}s)"));

            Console.WriteLine($"Took {sw.Elapsed.TotalSeconds:0}s, {r.Attempts} attempt(s). Tokens: in {r.InputTokens}, out {r.OutputTokens}, cache read {r.CacheReadTokens}, cache write {r.CacheWriteTokens}");
            if (r.Changes != null) Console.WriteLine("Changes:\n" + r.Changes);
            string outDir = Path.Combine(AppContext.BaseDirectory, "coach-trial");
            Directory.CreateDirectory(outDir);
            if (r.Code != null) File.WriteAllText(Path.Combine(outDir, "Brawler_v2.cs"), r.Code);
            if (!r.Success)
            {
                Console.WriteLine("FAILED: " + r.Error);
                foreach (string e in r.CompileErrors) Console.WriteLine("   " + e);
                return 1;
            }

            LoadedBot v2 = LoadedBot.Load(r.Assembly, r.BotTypeName);
            int oldWins = 0, newWins = 0, overruns = 0, faults = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                var c = new ArenaConfig(); ArenaLayouts.All[seed % ArenaLayouts.All.Count].ApplyTo(c);
                if (new Match(c, seed, new Brawler(), new Skirmisher()).RunToEnd().Winner == 0) oldWins++;
                var m = new Match(c, seed, v2.Create(), new Skirmisher());
                if (m.RunToEnd().Winner == 0) newWins++;
                overruns += m.Robots[0].BudgetOverruns;
                faults += m.Events.Count(e => e.Type == SimEventType.BotError && e.Value == 0f);
            }
            Console.WriteLine($"Brawler vs Skirmisher, 20 seeds across all arenas: old won {oldWins}, new won {newWins}. New bot: {overruns} budget overruns, {faults} crashes.");
            Console.WriteLine("New code saved to " + Path.Combine(outDir, "Brawler_v2.cs"));
            return 0;
        }
    }
}
