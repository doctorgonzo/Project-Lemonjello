using System;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Hunting with no enemy in sight (radar blocked by cover, the default since 2026-12-17): sample bots should keep
    /// moving and find each other, not park. Every sample bot against every other, every arena, two seeds.
    /// </summary>
    internal static class SearchChecks
    {
        private static readonly (string name, Func<IBot> make)[] Samples =
        {
            ("Brawler", () => new Brawler()), ("Skirmisher", () => new Skirmisher()), ("Dart", () => new Dart()),
            ("Titan", () => new Titan()), ("Sniper", () => new Sniper()),
        };

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Search: no enemy in sight, radar blocked by cover ===");
            var blind = new long[Samples.Length];
            var blindStill = new long[Samples.Length];
            int matches = 0, timeouts = 0;
            float seconds = 0f;
            foreach (ArenaLayout layout in ArenaLayouts.All)
                for (int a = 0; a < Samples.Length; a++)
                for (int b = 0; b < Samples.Length; b++)
                {
                    if (a == b) continue;
                    for (int seed = 1; seed <= 2; seed++)
                    {
                        var cfg = new ArenaConfig();
                        layout.ApplyTo(cfg);
                        var m = new Match(cfg, 300 + seed, Samples[a].make(), Samples[b].make(), Samples[a].name, Samples[b].name);
                        int[] who = { a, b };
                        while (!m.IsOver)
                        {
                            m.Step();
                            for (int i = 0; i < 2; i++)
                            {
                                Robot me = m.Robots[i], them = m.Robots[1 - i];
                                if (!me.Alive || !them.Alive || InSight(cfg, me.Position, them.Position)) continue;
                                blind[who[i]]++;
                                if (me.Speed < 15f) blindStill[who[i]]++;
                            }
                        }
                        matches++;
                        seconds += m.Time;
                        if (m.Time >= cfg.MaxMatchSeconds - 0.01f) timeouts++;
                    }
                }

            for (int i = 0; i < Samples.Length; i++)
                Console.WriteLine($"    {Samples[i].name,-10} out of sight {blind[i] / 60f / matches * 2f,5:0.0} s per match, standing still {Pct(blindStill[i], blind[i]),3:0}% of that");
            float still = Pct(blindStill.Sum(), blind.Sum());
            Console.WriteLine($"    {matches} matches, avg {seconds / matches:0.0} s, {timeouts} timeouts");
            check($"bots out of sight of the enemy keep moving (still {still:0}% of that time; at most 30%)", still <= 30f);
            check($"matches with radar blocked by cover mostly end before time is up ({timeouts}/{matches} timeouts; at most 1 in 6)", timeouts * 6 <= matches);
        }

        private static float Pct(long part, long whole) => whole == 0 ? 0f : part * 100f / whole;

        /// <summary>Line of sight within normal radar range, counting the arena's starting cover.</summary>
        private static bool InSight(ArenaConfig c, Vec2 a, Vec2 b)
        {
            if (Vec2.Distance(a, b) > c.RadarRange) return false;
            foreach (CoverSpec k in c.Cover)
                if (Geometry.SegmentVsBox(a, b - a, k.MinX, k.MinY, k.MaxX, k.MaxY, out float t, out _) && t < 1f) return false;
            return true;
        }
    }
}
