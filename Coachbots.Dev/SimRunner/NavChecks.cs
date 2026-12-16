using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Coach;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>The built-in navigation service: valid routes on every arena, budget charging, and a driving test.</summary>
    public static class NavChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Navigation");
            RouteChecks(check);
            QueryChecks(check);
            VarietyChecks(check);
            BudgetChecks(check);
            DrivingTest(check);
        }

        // ------------------------------------------------------------ helpers

        /// <summary>Runs one tick with robot 0 at <paramref name="at"/> and hands its sensors to <paramref name="probe"/>.</summary>
        private static void Probe(ArenaConfig cfg, Vec2 at, Action<ISensors> probe, Vec2? enemyAt = null, int seed = 1)
        {
            var c = Clone(cfg);
            c.CustomSpawns = true;
            c.Spawn0X = at.X; c.Spawn0Y = at.Y; c.Spawn0Heading = 0f;
            Vec2 e = enemyAt ?? new Vec2(c.ArenaWidth - 40f, c.ArenaHeight - 40f);
            c.Spawn1X = e.X; c.Spawn1Y = e.Y; c.Spawn1Heading = 180f;
            var m = new Match(c, seed, new ProbeBot(probe), new Idle());
            m.Step();
        }

        private static ArenaConfig Clone(ArenaConfig src)
        {
            var c = new ArenaConfig();
            foreach (var f in typeof(ArenaConfig).GetFields()) if (!f.IsInitOnly && !f.IsLiteral) f.SetValue(c, f.GetValue(src) is List<CoverSpec> l ? new List<CoverSpec>(l) : f.GetValue(src));
            return c;
        }

        private sealed class ProbeBot : IBot
        {
            private readonly Action<ISensors> _probe;
            private bool _done;
            public ProbeBot(Action<ISensors> probe) { _probe = probe; }
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c) { if (!_done) { _done = true; _probe(s); } }
        }

        private sealed class Idle : IBot
        {
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c) { }
        }

        private static bool FreeOf(ArenaConfig c, Vec2 p, float clearance)
        {
            if (p.X < clearance || p.Y < clearance || p.X > c.ArenaWidth - clearance || p.Y > c.ArenaHeight - clearance) return false;
            foreach (CoverSpec b in c.Cover)
                if (p.X > b.MinX - clearance && p.X < b.MaxX + clearance && p.Y > b.MinY - clearance && p.Y < b.MaxY + clearance) return false;
            return true;
        }

        private static List<Vec2> FreePoints(ArenaConfig c, int count, int seed, float clearance)
        {
            var rng = new Random(seed);
            var pts = new List<Vec2>();
            while (pts.Count < count)
            {
                var p = new Vec2((float)rng.NextDouble() * c.ArenaWidth, (float)rng.NextDouble() * c.ArenaHeight);
                if (FreeOf(c, p, clearance)) pts.Add(p);
            }
            return pts;
        }

        private static bool SegmentTouchesCover(ArenaConfig c, Vec2 a, Vec2 b, float grow)
        {
            foreach (CoverSpec k in c.Cover)
                if (Geometry.SegmentVsBox(a, b - a, k.MinX - grow, k.MinY - grow, k.MaxX + grow, k.MaxY + grow, out float t, out _) && t < 1f) return true;
            return false;
        }

        private static IEnumerable<(ArenaLayout layout, ArenaConfig cfg)> Arenas()
        {
            foreach (ArenaLayout layout in ArenaLayouts.All)
            {
                var cfg = new ArenaConfig();
                layout.ApplyTo(cfg);
                yield return (layout, cfg);
            }
        }

        // ------------------------------------------------------------ routes

        private static void RouteChecks(Action<string, bool> check)
        {
            int pairs = 0, found = 0, clean = 0, direct = 0, directExpected = 0, notShorter = 0;
            foreach (var (layout, cfg) in Arenas())
            {
                List<Vec2> starts = FreePoints(cfg, 25, 11, cfg.CollisionRadius + 12f);
                List<Vec2> goals = FreePoints(cfg, 8, 23, cfg.CollisionRadius + 12f);
                foreach (Vec2 st in starts)
                {
                    Probe(cfg, st, s =>
                    {
                        foreach (Vec2 g in goals)
                        {
                            pairs++;
                            NavPath p = s.Nav.PathTo(g);
                            if (!p.Found) continue;
                            found++;
                            bool ok = Vec2.Distance(p.Points[0], st) < 1f && Vec2.Distance(p.End, g) < 1f;
                            for (int i = 1; i < p.Points.Count && ok; i++)
                                if (SegmentTouchesCover(cfg, p.Points[i - 1], p.Points[i], cfg.CollisionRadius + 1f)) ok = false;
                            if (ok) clean++;
                            if (p.Length >= Vec2.Distance(st, g) - 0.01f) notShorter++;
                            if (!SegmentTouchesCover(cfg, st, g, cfg.CollisionRadius + cfg.NavClearanceMargin))
                            {
                                directExpected++;
                                if (p.Length <= Vec2.Distance(st, g) * 1.05f) direct++;
                            }
                        }
                    });
                }
            }
            check($"routes found between {pairs} random open points on every arena ({found} found)", found == pairs);
            check($"every route keeps the robot clear of cover and starts/ends where asked ({clean}/{found})", clean == found);
            check("no route is shorter than the straight line", notShorter == found);
            check($"open straight shots give a near-straight route, within 5% ({direct}/{directExpected})", direct == directExpected);

            // A goal inside cover ends at the nearest spot the robot fits, still a valid route.
            var cross = Arenas().First(a => a.cfg.Cover.Count > 0).cfg;
            CoverSpec box = cross.Cover[0];
            Vec2 inside = new Vec2((box.MinX + box.MaxX) * 0.5f, (box.MinY + box.MaxY) * 0.5f);
            bool endsOutside = false;
            Probe(cross, FreePoints(cross, 1, 5, 60f)[0], s =>
            {
                NavPath p = s.Nav.PathTo(inside);
                endsOutside = p.Found && FreeOf(cross, p.End, cross.CollisionRadius);
            });
            check("a goal inside cover routes to the nearest spot outside it", endsOutside);

            // The enemy: routes swing around it, unless asked not to (ramming).
            var open = new ArenaConfig();
            Vec2 from = new Vec2(300f, 450f), to = new Vec2(1300f, 450f), enemy = new Vec2(800f, 450f);
            bool swings = false, straight = false;
            Probe(open, from, s =>
            {
                // Radar has to have seen the enemy for avoidance to apply; spawn faces it and the opening radar is long.
                bool seen = s.Contacts.Count > 0;
                NavPath around = s.Nav.PathTo(to);
                NavPath ram = s.Nav.PathTo(to, avoidEnemy: false);
                float clearance = float.MaxValue;
                for (int i = 1; i < around.Points.Count; i++)
                    clearance = MathF.Min(clearance, DistToSegment(enemy, around.Points[i - 1], around.Points[i]));
                swings = seen && around.Found && clearance > open.CollisionRadius * 2f;
                straight = ram.Found && ram.Points.Count == 2;
            }, enemy);
            check("routes swing around a robot the radar can see", swings);
            check("avoidEnemy: false drives straight through it (for ramming)", straight);
        }

        private static float DistToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float t = ab.LengthSquared > 0f ? ArenaMath.Clamp01(Vec2.Dot(p - a, ab) / ab.LengthSquared) : 0f;
            return Vec2.Distance(p, a + ab * t);
        }

        // ------------------------------------------------------------ cover / firing spot / flank

        private static void QueryChecks(Action<string, bool> check)
        {
            int coverAsked = 0, coverOk = 0, fireAsked = 0, fireOk = 0, flankAsked = 0, flankOk = 0;
            foreach (var (layout, cfg) in Arenas())
            {
                if (cfg.Cover.Count == 0) continue;
                List<Vec2> pts = FreePoints(cfg, 12, 41, cfg.CollisionRadius + 12f);
                for (int i = 0; i + 1 < pts.Count; i += 2)
                {
                    Vec2 me = pts[i], threat = pts[i + 1];
                    Probe(cfg, me, s =>
                    {
                        coverAsked++;
                        if (s.Nav.FindCover(threat, out Vec2 spot, 3000f))
                            if (FreeOf(cfg, spot, cfg.CollisionRadius) && SegmentTouchesCover(cfg, threat, spot, 0f) && s.Nav.PathTo(spot).Found) coverOk++;

                        fireAsked++;
                        if (s.Nav.FindFiringSpot(threat, 300f, out Vec2 fire, 3000f))
                            if (FreeOf(cfg, fire, cfg.CollisionRadius) && !SegmentTouchesCover(cfg, fire, threat, 0f)) fireOk++;

                        flankAsked++;
                        NavPath f = s.Nav.FlankRoute(threat, ArenaMath.AngleTo(threat, me));
                        if (f.Found && !SegmentTouchesCover(cfg, f.End, threat, 0f)
                            && MathF.Abs(ArenaMath.AngleDelta(ArenaMath.AngleTo(threat, me), ArenaMath.AngleTo(threat, f.End))) > 60f) flankOk++;
                    });
                }
            }
            check($"FindCover gives a reachable spot hidden from the threat ({coverOk}/{coverAsked})", coverOk >= coverAsked * 9 / 10);
            check($"FindFiringSpot gives an open spot with a clear shot ({fireOk}/{fireAsked})", fireOk == fireAsked);
            check($"FlankRoute ends off the enemy's nose with a clear shot ({flankOk}/{flankAsked})", flankOk >= flankAsked * 9 / 10);
        }

        // ------------------------------------------------------------ variety

        private static void VarietyChecks(Action<string, bool> check)
        {
            string RouteKey(ArenaConfig cfg, Vec2 from, Vec2 to, int seed)
            {
                string key = "";
                Probe(cfg, from, s => key = string.Join(";", s.Nav.PathTo(to).Points.Select(p => $"{p.X:0.0},{p.Y:0.0}")), null, seed);
                return key;
            }

            int arenas = 0, variedArenas = 0;
            bool repeatable = true, flatWhenOff = true;
            foreach (var (layout, cfg) in Arenas())
            {
                if (cfg.Cover.Count == 0) continue;
                arenas++;
                var from = new Vec2(layout.Spawn0X, layout.Spawn0Y);
                var to = new Vec2(layout.Spawn1X, layout.Spawn1Y);
                var keys = new HashSet<string>();
                for (int seed = 1; seed <= 12; seed++) keys.Add(RouteKey(cfg, from, to, seed));
                if (keys.Count > 1) variedArenas++;
                repeatable &= RouteKey(cfg, from, to, 5) == RouteKey(cfg, from, to, 5);

                var off = Clone(cfg);
                off.NavRouteVariety = 0f; off.NavCornerVariety = 0f; off.NavWander = 0f;
                var offKeys = new HashSet<string>();
                for (int seed = 1; seed <= 6; seed++) offKeys.Add(RouteKey(off, from, to, seed));
                flatWhenOff &= offKeys.Count == 1;
                Console.WriteLine($"    {layout.Name,-12} spawn-to-spawn: {keys.Count} different routes over 12 seeds");
            }
            check($"routes vary between seeds ({variedArenas}/{arenas} arenas with cover)", variedArenas == arenas);
            check("the same seed always gives the same route", repeatable);
            check("variety 0 gives the same route on every seed", flatWhenOff);
        }

        // ------------------------------------------------------------ budget

        private const string SpamSource = @"
using Coachbots.Api;
namespace NavTest
{
    public class NavSpam : IBot
    {
        public void OnStart(BotInfo info) { }
        public void OnTick(ISensors s, IControls c)
        {
            for (int i = 0; i < CALLS; i++) s.Nav.PathTo(new Vec2(800f, 200f));
        }
    }
}";

        private static void BudgetChecks(Action<string, bool> check)
        {
            int Overruns(int calls)
            {
                CompileResult cr = BotCompiler.Compile(SpamSource.Replace("CALLS", calls.ToString()));
                if (!cr.Success) { Console.WriteLine("    " + string.Join(" | ", cr.Errors)); return -1; }
                var m = new Match(new ArenaConfig(), 1, LoadedBot.Load(cr.Assembly, cr.BotTypeName).Create(), new Brawler());
                for (int i = 0; i < 30; i++) m.Step();
                return m.Robots[0].BudgetOverruns;
            }
            var cfg = new ArenaConfig();
            const long budget = 200_000; // LoadedBot.TickBudget default
            int fits = (int)(budget / cfg.NavPlanCost) / 2, tooMany = (int)(budget / cfg.NavPlanCost) + 10;
            int a = Overruns(fits), b = Overruns(tooMany);
            check($"sandboxed bot: {fits} route plans a tick fit the budget", a == 0);
            check($"sandboxed bot: {tooMany} route plans a tick overrun it (each costs {cfg.NavPlanCost} ops)", b > 0);
        }

        // ------------------------------------------------------------ driving

        /// <summary>Drives to a list of goals, either with the old look-ahead steering or the planned routes.</summary>
        private sealed class Driver : SampleBotBase
        {
            private readonly bool _planned;
            private readonly Vec2[] _goals;
            private int _i, _side = 1;
            public int Reached, StuckTicks;

            public Driver(bool planned, Vec2[] goals) { _planned = planned; _goals = goals; }

            protected override void Think(ISensors s, IControls c)
            {
                Vec2 g = _goals[_i % _goals.Length];
                if (Vec2.Distance(s.Position, g) < 45f) { Reached++; _i++; g = _goals[_i % _goals.Length]; }
                float h = _planned ? GoTo(s, g) : OldNavigate(s, ArenaMath.AngleTo(s.Position, g));
                float off = Steer(s, c, h);
                c.Throttle = MathF.Abs(off) < 70f ? 1f : 0.3f;
                c.RadarTurn = 1f;
                if (s.CanMove && MathF.Abs(s.Speed) < 8f) StuckTicks++;
            }

            /// <summary>The sample bots' steering before the navigation service (probe ahead, swing left/right).</summary>
            private float OldNavigate(ISensors s, float desired)
            {
                desired = AvoidWalls(s, desired);
                const float look = 150f, inflate = 40f;
                if (ClearLine(s.Position, s.Position + Vec2.FromAngle(desired, look), inflate)) return desired;
                for (float step = 20f; step <= 140f; step += 20f)
                    for (int k = 0; k < 2; k++)
                    {
                        int side = k == 0 ? _side : -_side;
                        float a = desired + side * step;
                        if (ClearLine(s.Position, s.Position + Vec2.FromAngle(a, look), inflate)) { _side = side; return a; }
                    }
                return desired + _side * 150f;
            }
        }

        private static void DrivingTest(Action<string, bool> check)
        {
            Console.WriteLine("  driving test: 60 s per arena per seed, random goals, old steering vs planned routes");
            int oldTotal = 0, newTotal = 0, oldStuck = 0, newStuck = 0, ticks = 0;
            foreach (var (layout, cfg) in Arenas())
            {
                if (cfg.Cover.Count == 0) continue;
                int o = 0, n = 0, os = 0, ns = 0;
                for (int seed = 1; seed <= 3; seed++)
                {
                    Vec2[] goals = FreePoints(cfg, 40, 100 + seed, cfg.CollisionRadius + 20f).ToArray();
                    foreach (bool planned in new[] { false, true })
                    {
                        var c = Clone(cfg);
                        c.CustomSpawns = true;
                        c.Spawn0X = layout.Spawn0X; c.Spawn0Y = layout.Spawn0Y; c.Spawn0Heading = layout.Spawn0Heading;
                        c.Spawn1X = c.ArenaWidth - 40f; c.Spawn1Y = 40f; c.Spawn1Heading = 180f; // parked out of the way
                        var d = new Driver(planned, goals);
                        var m = new Match(c, seed, d, new Idle());
                        int t = 60 * c.TickRate;
                        for (int i = 0; i < t; i++) m.Step();
                        if (planned) { n += d.Reached; ns += d.StuckTicks; } else { o += d.Reached; os += d.StuckTicks; ticks += t; }
                    }
                }
                Console.WriteLine($"    {layout.Name,-12} goals reached: old {o,3}  planned {n,3}   stuck time: old {100f * os / (3 * 60 * cfg.TickRate),4:0.0}%  planned {100f * ns / (3 * 60 * cfg.TickRate),4:0.0}%");
                oldTotal += o; newTotal += n; oldStuck += os; newStuck += ns;
            }
            Console.WriteLine($"    {"ALL",-12} goals reached: old {oldTotal,3}  planned {newTotal,3}   stuck time: old {100f * oldStuck / ticks,4:0.0}%  planned {100f * newStuck / ticks,4:0.0}%");
            check("planned routes reach more goals than the old steering", newTotal > oldTotal);
            check("planned routes spend less time stuck than the old steering", newStuck < oldStuck);
        }
    }
}
