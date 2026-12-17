using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Server;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;
using Match = Coachbots.Sim.Match;

namespace Coachbots.Dev
{
    /// <summary>The server's zone log: its stretches add up to the match's own hold time, and a zone win shows how it was earned.</summary>
    public static class ZoneLogChecks
    {
        private sealed class ListLogger : ILogger
        {
            public readonly List<string> Lines = new List<string>();
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel level) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception e, Func<TState, Exception, string> format) => Lines.Add(format(state, e));
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== The zone in the server's log");
            int matches = 0, zoneWins = 0, bad = 0;
            List<string> shown = null;
            foreach (ArenaLayout l in ArenaLayouts.All)
                for (int seed = 0; seed < 6; seed++)
                {
                    var cfg = new ArenaConfig(); l.ApplyTo(cfg);
                    var m = new Match(cfg, 4100 + seed, new Titan(), new Dart(), "Titan", "Dart");
                    var log = new ListLogger();
                    var zl = new ZoneLog(log, "TEST", t => m.Robots.Where(r => r.Team == t).Select(r => r.Name).First());
                    while (!m.IsOver) { m.Step(); zl.Step(m); }
                    matches++;
                    // Add up every "held by" stretch per side and compare with the match's own count.
                    var sums = new Dictionary<string, float>();
                    foreach (string line in log.Lines)
                    {
                        System.Text.RegularExpressions.Match g = Regex.Match(line, @"zone held by (\w+) from [\d.]+s to [\d.]+s \(([\d.]+) s;");
                        if (g.Success) sums[g.Groups[1].Value] = (sums.TryGetValue(g.Groups[1].Value, out float s) ? s : 0f) + float.Parse(g.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                    }
                    foreach (Robot r in m.Robots)
                    {
                        float logged = sums.TryGetValue(r.Name, out float v) ? v : 0f;
                        if (MathF.Abs(logged - m.ZoneHold(r.Team)) > 0.05f * Math.Max(1, log.Lines.Count)) bad++;
                    }
                    if (m.Result.ByZone) { zoneWins++; if (shown == null) shown = log.Lines.Prepend($"{l.Name} seed {4100 + seed}: {m.Result.Reason} at {m.Result.Seconds:0.0}s").ToList(); }
                }
            check($"the zone log's stretches add up to each side's hold time ({matches} matches, {zoneWins} won by the zone)", bad == 0 && matches > 0);
            if (shown != null) foreach (string line in shown) Console.WriteLine("      " + line);
            check("a zone win's log shows how the time was earned", shown != null && shown.Any(s => s.Contains("zone totals")));
        }
    }
}
