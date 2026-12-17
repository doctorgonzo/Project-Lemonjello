using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>Destructible cover (designer 2026-12-16): chunks, damage, holes, navigation, frame size and speed.</summary>
    public static class CoverChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Destructible cover");
            GridChecks(check);
            DamageChecks(check);
            HoleChecks(check);
            NavChecks(check);
            DeterminismChecks(check);
            MirrorChecks(check);
            BotChecks(check);
            ShootCoverChecks(check);
            Measure(check);
        }

        // ------------------------------------------------------------ helpers

        private sealed class Idle : IBot
        {
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c) { }
        }

        private sealed class InfoBot : IBot
        {
            private readonly Action<BotInfo> _start;
            public InfoBot(Action<BotInfo> start) { _start = start; }
            public void OnStart(BotInfo info) => _start(info);
            public void OnTick(ISensors s, IControls c) { }
        }

        private static ArenaConfig Arena(string name, bool radarThroughCover = true)
        {
            var c = new ArenaConfig { RadarSeesThroughCover = radarThroughCover };
            ArenaLayouts.All.First(a => a.Name == name).ApplyTo(c);
            return c;
        }

        /// <summary>One cover block, robot 0 and robot 1 where the check wants them.</summary>
        private static ArenaConfig OneBlock(CoverSpec block, Vec2 r0, Vec2 r1)
        {
            var c = new ArenaConfig { CustomSpawns = true, Spawn0X = r0.X, Spawn0Y = r0.Y, Spawn0Heading = 0f, Spawn1X = r1.X, Spawn1Y = r1.Y, Spawn1Heading = 180f };
            c.Cover = new List<CoverSpec> { block };
            return c;
        }

        /// <summary>Removes chunks outright (test set-up; no events).</summary>
        private static void Destroy(Match m, params int[] chunks)
        {
            foreach (int i in chunks) m.CoverField.Damage(i, 1e9f, out _);
        }

        private static int HitsToKill(ArenaConfig c, WeaponSpec w) => (int)MathF.Ceiling(c.CoverChunkHealth / w.Damage);

        private static double Area(IEnumerable<ArenaRect> rects) => rects.Sum(r => (double)(r.MaxX - r.MinX) * (r.MaxY - r.MinY));

        // ------------------------------------------------------------ the chunk grid

        private static void GridChecks(Action<string, bool> check)
        {
            bool exact = true, ordered = true, sized = true, whole = true;
            var counts = new List<string>();
            float smallest = float.MaxValue, largest = 0f;
            foreach (ArenaLayout layout in ArenaLayouts.All)
            {
                var cfg = new ArenaConfig();
                layout.ApplyTo(cfg);
                var m = new Match(cfg, 1, new Idle(), new Idle());
                IReadOnlyList<CoverChunk> ch = m.CoverChunks;
                counts.Add($"{layout.Name} {ch.Count} chunks in {cfg.Cover.Count} blocks");
                for (int i = 0; i < ch.Count; i++)
                    ordered &= ch[i].Index == i && (i == 0 || ch[i].Block >= ch[i - 1].Block) && ch[i].Health == cfg.CoverChunkHealth && ch[i].MaxHealth == cfg.CoverChunkHealth && ch[i].Alive;
                for (int b = 0; b < cfg.Cover.Count; b++)
                {
                    CoverSpec s = cfg.Cover[b];
                    List<CoverChunk> mine = ch.Where(k => k.Block == b).ToList();
                    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                    foreach (CoverChunk k in mine)
                    {
                        ArenaRect r = k.Rect;
                        float w = r.MaxX - r.MinX, h = r.MaxY - r.MinY;
                        minX = Math.Min(minX, r.MinX); minY = Math.Min(minY, r.MinY); maxX = Math.Max(maxX, r.MaxX); maxY = Math.Max(maxY, r.MaxY);
                        exact &= w > 0f && h > 0f && r.MinX >= s.MinX && r.MinY >= s.MinY && r.MaxX <= s.MaxX && r.MaxY <= s.MaxY;
                        // A side is about robot-sized, unless the whole block is thinner than that.
                        foreach ((float side, float blockSide) in new[] { (w, s.MaxX - s.MinX), (h, s.MaxY - s.MinY) })
                        {
                            if (blockSide >= cfg.CoverChunkSize * 1.5f)
                            {
                                sized &= side >= cfg.CoverChunkSize * 0.75f && side <= cfg.CoverChunkSize * 1.34f;
                                smallest = Math.Min(smallest, side); largest = Math.Max(largest, side);
                            }
                            else sized &= side == blockSide;
                        }
                        // No overlaps: any two chunks of a block are apart or share only an edge (the exact same number).
                        foreach (CoverChunk o in mine)
                            if (o.Index > k.Index) exact &= o.Rect.MinX >= r.MaxX || o.Rect.MaxX <= r.MinX || o.Rect.MinY >= r.MaxY || o.Rect.MaxY <= r.MinY;
                    }
                    // No gaps: the pieces lie inside the block, don't overlap, reach its edges exactly and add up to its area.
                    double blockArea = (double)(s.MaxX - s.MinX) * (s.MaxY - s.MinY);
                    exact &= mine.Count > 0 && minX == s.MinX && minY == s.MinY && maxX == s.MaxX && maxY == s.MaxY && Math.Abs(Area(mine.Select(k => k.Rect)) - blockArea) < blockArea * 1e-5;
                }
                // Untouched, every block is one solid rectangle (no seams for robots or routes), and Cover lists every chunk.
                whole &= m.Cover.Count == ch.Count && m.CoverField.Solid.Length == cfg.Cover.Count
                    && m.CoverField.Solid.Select((r, i) => r.MinX == cfg.Cover[i].MinX && r.MinY == cfg.Cover[i].MinY && r.MaxX == cfg.Cover[i].MaxX && r.MaxY == cfg.Cover[i].MaxY).All(x => x);
            }
            Console.WriteLine("   " + string.Join("; ", counts));
            check("every cover block is cut into chunks that cover it exactly: no gaps, no overlaps, edges shared exactly", exact);
            check($"chunks are about robot-sized ({smallest:0.#} to {largest:0.#} units a side, target {new ArenaConfig().CoverChunkSize:0}); a side thinner than 1.5 chunks isn't cut", sized);
            check("chunk indexes are in a fixed order (block by block), all at full health at the start", ordered);
            check("untouched cover is one solid rectangle per block, and Match.Cover lists every chunk", whole);

            var thin = new Match(OneBlock(new CoverSpec(700f, 300f, 730f, 610f), new Vec2(200f, 450f), new Vec2(1400f, 450f)), 1, new Idle(), new Idle());
            check($"a 30 x 310 wall becomes a single row of {thin.CoverChunks.Count} chunks", thin.CoverChunks.Count == 5 && thin.CoverChunks.All(k => k.Rect.MinX == 700f && k.Rect.MaxX == 730f));
        }

        // ------------------------------------------------------------ damage

        private static void DamageChecks(Action<string, bool> check)
        {
            // A 60 x 300 wall (five chunks). Robot 0 shoots chunk 2; robot 1 stands right behind it.
            var block = new CoverSpec(700f, 300f, 760f, 600f);
            foreach (WeaponType weapon in new[] { WeaponType.MainGun, WeaponType.MachineGun })
            {
                ArenaConfig cfg = OneBlock(block, new Vec2(weapon == WeaponType.MainGun ? 450f : 600f, 450f), new Vec2(900f, 450f));
                cfg.StartEnergy = 100f;
                WeaponSpec w = weapon == WeaponType.MainGun ? cfg.MainGun : cfg.MachineGun;
                var shooter = new ScriptedBot((s, c) => { if (weapon == WeaponType.MainGun) c.FireMainGun = true; else c.FireMachineGun = true; });
                var m = new Match(cfg, 3, shooter, new Idle());
                int need = HitsToKill(cfg, w);
                while (m.Tick < 60 * 20 && m.CoverChunks[2].Alive) m.Step();
                var hits = m.Events.Where(e => e.Type == SimEventType.CoverHit).ToList();
                var gone = m.Events.Where(e => e.Type == SimEventType.CoverDestroyed).ToList();
                bool stoppedWhileUp = !m.Events.Any(e => e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet);
                bool eventsOk = hits.Count == need && hits.All(e => e.Robot == 0 && e.Weapon == weapon && e.Value == w.Damage && e.Value2 == 2f && MathF.Abs(e.Position.X - 700f) < 0.01f)
                    && gone.Count == 1 && gone[0].Value2 == 2f && gone[0].Robot == 0 && gone[0].Position.Equals(m.CoverChunks[2].Rect.Center) && gone[0].Tick == hits[hits.Count - 1].Tick;
                check($"a chunk dies after exactly {need} {weapon} hits ({cfg.CoverChunkHealth:0} health / {w.Damage:0} damage, no armor), with a CoverHit per hit and one CoverDestroyed",
                    eventsOk && !m.CoverChunks[2].Alive && m.CoverChunks[2].Health == 0f && m.CoverChunks.Count(k => k.Alive) == 4 && m.Cover.Count == 4 && m.CoverChunksDestroyed == 1);
                check($"{weapon}: live cover stops every shot", stoppedWhileUp);
                int before = m.Events.Count;
                for (int i = 0; i < 60 * 4; i++) m.Step();
                bool through = m.Events.Skip(before).Any(e => (e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet) && e.Robot == 1 && e.OtherRobot == 0);
                bool noMoreCover = !m.Events.Skip(before).Any(e => e.Type == SimEventType.CoverHit);
                check($"{weapon}: shots fly through the hole and hit the robot behind it; the chunks beside the hole are untouched",
                    through && noMoreCover && m.CoverChunks.Where(k => k.Index != 2).All(k => k.Health == k.MaxHealth));
            }

            // A drone hovering in front of the wall shoots at robot 1 behind it.
            {
                ArenaConfig cfg = OneBlock(block, new Vec2(100f, 820f), new Vec2(800f, 450f));
                cfg.DroneCount = 1; cfg.DroneSpeed = 0f;
                var m = new Match(cfg, 5, new Idle(), new Idle());
                m.MirrorDrones[0].Position = new Vec2(560f, 450f);
                int need = HitsToKill(cfg, cfg.DroneGun);
                while (m.Tick < 60 * 30 && m.CoverChunks[2].Alive) m.Step();
                var hits = m.Events.Where(e => e.Type == SimEventType.CoverHit).ToList();
                bool ok = hits.Count == need && hits.All(e => e.Robot == -1 && e.Weapon == WeaponType.DroneGun && e.Value2 == 2f) && hits.Take(need - 1).All(e => e.Value == cfg.DroneGun.Damage)
                    && MathF.Abs(hits.Sum(e => e.Value) - cfg.CoverChunkHealth) < 0.001f && !m.Events.Any(e => e.Type == SimEventType.Hit);
                SimEvent gone = m.Events.FirstOrDefault(e => e.Type == SimEventType.CoverDestroyed);
                int before = m.Events.Count;
                for (int i = 0; i < 60 * 4; i++) m.Step();
                bool through = m.Events.Skip(before).Any(e => (e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet) && e.Robot == 1 && e.Weapon == WeaponType.DroneGun);
                check($"drone fire damages cover at full value: the chunk dies after {need} drone hits (shooter -1), then the drone's shots reach the robot behind ({hits.Count} hits)",
                    ok && gone != null && gone.Robot == -1 && through);
            }

            // A destroyed chunk takes nothing more; a hit never takes more than the health left.
            {
                var m = new Match(OneBlock(block, new Vec2(200f, 450f), new Vec2(1400f, 450f)), 1, new Idle(), new Idle());
                float a = m.CoverField.Damage(0, 80f, out bool d1), b = m.CoverField.Damage(0, 30f, out bool d2), c = m.CoverField.Damage(0, 30f, out bool d3);
                check("a hit takes at most the health a chunk has left, and a destroyed chunk takes no more", a == 80f && !d1 && b == 10f && d2 && c == 0f && !d3 && m.CoverChunks[0].Health == 0f);
            }
        }

        // ------------------------------------------------------------ holes: driving, radar, line of sight

        private static void HoleChecks(Action<string, bool> check)
        {
            // An 80 x 190 pillar: three chunks stacked, each 63.3 tall. Robot 0 drives straight at the middle one.
            var block = new CoverSpec(700f, 560f, 780f, 750f);
            float Drive(bool hole)
            {
                var m = new Match(OneBlock(block, new Vec2(560f, 655f), new Vec2(1400f, 200f)), 1, new ScriptedBot((s, c) => c.Throttle = 1f), new Idle());
                if (hole) Destroy(m, 1);
                for (int i = 0; i < 60 * 4; i++) m.Step();
                return m.Robots[0].Position.X;
            }
            float blocked = Drive(false), through = Drive(true);
            check($"a robot is stopped by a live chunk (x = {blocked:0}) and drives through the hole once it is destroyed (x = {through:0})", MathF.Abs(blocked - 670f) < 0.5f && through > 900f);

            // A broken block has no snags: pressed against a flat face made of leftover rectangles, a robot stays put.
            {
                ArenaConfig cfg = Arena("Crossroads");
                cfg.CustomSpawns = true; cfg.Spawn0X = 440f; cfg.Spawn0Y = 590f; cfg.Spawn0Heading = 0f; cfg.Spawn1X = 1500f; cfg.Spawn1Y = 60f;
                var m = new Match(cfg, 1, new ScriptedBot((s, c) => c.Throttle = 1f), new Idle());
                Destroy(m, 4, 5);   // block 0 is 3 x 3: knock out the middle and right chunks of its middle row
                for (int i = 0; i < 60 * 3; i++) m.Step();
                Vec2 p = m.Robots[0].Position;
                check($"a robot pushing on the flat side of a broken block isn't shoved along it (the block is now {m.CoverField.Solid.Length - 3} rectangles; robot at {p.X:0.0},{p.Y:0.0})",
                    MathF.Abs(p.X - 530f) < 0.01f && p.Y == 590f && m.CoverField.Solid.Length == 6);
            }

            // The Wall, radar blocked by cover: robots face each other through chunk 3 of the centre wall.
            {
                ArenaConfig cfg = Arena("The Wall", radarThroughCover: false);
                bool seenByBot = false;
                var watcher = new ScriptedBot((s, c) => seenByBot = s.Contacts.Count > 0);
                var m = new Match(cfg, 1, watcher, new Idle());
                Robot a = m.Robots[0], b = m.Robots[1];
                m.Step();
                bool hidden = !m.InRadarCone(a, b.Position, 5000f, out _, out _) && m.BlockedByCover(a.Position, b.Position) && !seenByBot;
                bool clearShotBefore = true, clearShotAfter = false;
                var probe = new Match(cfg, 1, new ScriptedBot((s, c) =>
                {
                    if (s.Time < 0.01f) clearShotBefore = s.Nav.ClearShot(s.Position, new Vec2(1400f, 450f));
                    else clearShotAfter = s.Nav.ClearShot(s.Position, new Vec2(1400f, 450f));
                }), new Idle());
                probe.Step(); Destroy(probe, 3); probe.Step();
                Destroy(m, 3);
                m.Step(); m.Step();
                bool open = m.InRadarCone(a, b.Position, 5000f, out _, out _) && !m.BlockedByCover(a.Position, b.Position) && seenByBot;
                check("with radar blocked by cover, the wall hides the enemy; shoot out the chunk between them and radar and line of sight open (also Nav.ClearShot)",
                    hidden && open && !clearShotBefore && clearShotAfter);
                int n = m.CoverChunks.Count;
                Destroy(m, Enumerable.Range(0, n).ToArray());
                check("with every chunk destroyed nothing is left: Match.Cover is empty, CoverChunks keeps its length",
                    m.Cover.Count == 0 && m.CoverChunks.Count == n && m.CoverChunks.All(k => !k.Alive) && m.CoverField.Solid.Length == 0 && m.CoverChunksDestroyed == n);
            }

            // Bots are told: BotInfo.Cover is the live list.
            {
                BotInfo info = null;
                int seenAtStart = -1;
                var bot = new InfoBot(i => { info = i; seenAtStart = i.Cover.Count; });
                var m = new Match(Arena("Two Pillars"), 1, bot, new Idle());
                Destroy(m, 0);
                ArenaRect gone = m.CoverChunks[0].Rect;
                bool live = info.Cover.All(r => !gone.Contains(r.Center)) && info.Cover.Count > 0 && info.CoverChunkHealth == m.Config.CoverChunkHealth;
                check($"BotInfo.Cover is live: {seenAtStart} rectangles at the start, and exactly the standing cover after a chunk is destroyed ({info.Cover.Count} rectangles)",
                    live && Math.Abs(Area(info.Cover) - Area(m.Cover)) < 1.0);
            }
        }

        // ------------------------------------------------------------ navigation

        /// <summary>True if a robot driving the route stays clear of every standing chunk.</summary>
        private static bool RouteClear(Match m, NavPath p)
        {
            float rad = m.Config.CollisionRadius;
            for (int i = 1; i < p.Points.Count; i++)
            {
                Vec2 a = p.Points[i - 1], d = p.Points[i] - a;
                foreach (ArenaRect r in m.Cover)
                    if (Geometry.SegmentVsBox(a, d, r.MinX - rad + 0.5f, r.MinY - rad + 0.5f, r.MaxX + rad - 0.5f, r.MaxY + rad - 0.5f, out float t, out _) && t < 1f) return false;
            }
            return true;
        }

        private static void NavChecks(Action<string, bool> check)
        {
            // The Wall: from left of the centre wall to right of it.
            {
                ArenaConfig cfg = Arena("The Wall");
                cfg.CustomSpawns = true; cfg.Spawn0X = 600f; cfg.Spawn0Y = 450f; cfg.Spawn1X = 1500f; cfg.Spawn1Y = 60f;
                cfg.NavWander = 0f;
                NavPath path = null;
                var m = new Match(cfg, 1, new ScriptedBot((s, c) => path = s.Nav.PathTo(new Vec2(1000f, 450f))), new Idle());
                var nav = (Navigator)m.Robots[0].Nav;
                m.Step();
                NavPath around = path;
                m.Step();
                int idle = nav.Rebuilds;
                Destroy(m, 3);
                m.Step();
                NavPath oneGone = path;
                int afterOne = nav.Rebuilds;
                Destroy(m, 2);
                m.Step(); m.Step();
                NavPath twoGone = path;
                bool viaHole = twoGone.Found && twoGone.Points.All(q => q.Y > 364f && q.Y < 479f) && RouteClear(m, twoGone);
                check($"navigation routes through a new hole once a robot fits: around the wall {around.Length:0} units, one chunk out (57 wide, too tight) {oneGone.Length:0}, two chunks out {twoGone.Length:0}",
                    around.Found && around.Length > 550f && oneGone.Found && oneGone.Length > 550f && viaHole && twoGone.Length < 420f);
                check($"the route map is rebuilt only when cover has changed, on the robot's next question ({idle} rebuilds while nothing changed, {afterOne} after one chunk, {nav.Rebuilds} after two)",
                    idle == 0 && afterOne == 1 && nav.Rebuilds == 2);
            }

            // FindCover: a spot it returns is always hidden by cover that is still standing.
            {
                int asked = 0, found = 0, bad = 0, stale = 0;
                bool emptyOk = true;
                foreach (ArenaLayout layout in ArenaLayouts.All)
                {
                    var cfg = new ArenaConfig();
                    layout.ApplyTo(cfg);
                    var rng = new Random(11);
                    Vec2 threat = new Vec2(cfg.Spawn1X, cfg.Spawn1Y);
                    bool has = false, free = false;
                    Vec2 spot = Vec2.Zero;
                    var m = new Match(cfg, 2, new ScriptedBot((s, c) => { has = s.Nav.FindCover(threat, out spot, 3000f); free = s.Nav.IsFree(spot); }), new Idle());
                    Vec2 last = Vec2.Zero;
                    bool hadLast = false;
                    while (true)
                    {
                        m.Step();
                        asked++;
                        if (has)
                        {
                            found++;
                            if (!m.BlockedByCover(threat, spot) || !free) bad++;
                            // The spot from before the last chunk died: if its cover is gone, the fresh answer must not repeat it.
                            if (hadLast && !m.BlockedByCover(threat, last) && Vec2.Distance(last, spot) < 0.01f) stale++;
                        }
                        last = spot; hadLast = has;
                        List<CoverChunk> alive = m.CoverChunks.Where(k => k.Alive).ToList();
                        if (alive.Count == 0) { emptyOk &= !has; break; }
                        Destroy(m, alive[rng.Next(alive.Count)].Index);
                    }
                    m.Step();
                    emptyOk &= !has;
                }
                check($"FindCover never returns a spot whose cover is gone ({found} spots over {asked} questions while every arena's cover is destroyed chunk by chunk; none once it is all gone)",
                    bad == 0 && stale == 0 && found > 40 && emptyOk);
            }

            // Routes on broken arenas: every route found stays clear of the cover still standing.
            {
                int routes = 0, bad = 0, unfound = 0;
                foreach (ArenaLayout layout in ArenaLayouts.All)
                {
                    var cfg = new ArenaConfig();
                    layout.ApplyTo(cfg);
                    var rng = new Random(23);
                    var paths = new List<NavPath>();
                    var goals = new[] { new Vec2(cfg.Spawn1X, cfg.Spawn1Y), new Vec2(800f, 450f), new Vec2(800f, 820f), new Vec2(1300f, 120f), new Vec2(650f, 620f) };
                    var m = new Match(cfg, 4, new ScriptedBot((s, c) => { paths.Clear(); foreach (Vec2 g in goals) paths.Add(s.Nav.PathTo(g, false)); }), new Idle());
                    while (true)
                    {
                        m.Step();
                        foreach (NavPath p in paths) { routes++; if (!p.Found) unfound++; else if (!RouteClear(m, p)) bad++; }
                        List<CoverChunk> alive = m.CoverChunks.Where(k => k.Alive).ToList();
                        if (alive.Count == 0) break;
                        Destroy(m, alive[rng.Next(alive.Count)].Index);
                    }
                }
                check($"routes planned while cover breaks up never cross a standing chunk ({routes} routes on {ArenaLayouts.All.Count} arenas, {unfound} not found, {bad} bad)", bad == 0 && unfound == 0);
            }

            // The rebuilt map depends on which chunks stand, not on when it was rebuilt; and it replays.
            {
                List<Vec2> Route(bool askEachTime, int seed)
                {
                    ArenaConfig cfg = Arena("Crossroads");
                    NavPath path = null;
                    bool ask = true;
                    var m = new Match(cfg, seed, new ScriptedBot((s, c) => { if (ask) path = s.Nav.PathTo(new Vec2(820f, 830f), false); }), new Idle());
                    foreach (int k in new[] { 4, 13, 12, 22, 31, 30, 8 })
                    {
                        ask = askEachTime;
                        m.Step();
                        Destroy(m, k);
                    }
                    ask = true;
                    m.Step();
                    return path.Points.ToList();
                }
                List<Vec2> a = Route(true, 9), b = Route(false, 9), a2 = Route(true, 9), other = Route(true, 10);
                Console.WriteLine($"   route on broken Crossroads: {string.Join(" > ", a.Select(q => $"{q.X:0},{q.Y:0}"))} (other seed: {string.Join(" > ", other.Select(q => $"{q.X:0},{q.Y:0}"))}); same late {a.SequenceEqual(b)}, replay {a.SequenceEqual(a2)}");
                check("a route on broken cover is the same whether the map was rebuilt after every chunk or once at the end, and the same on a replay (still varied by seed)",
                    a.SequenceEqual(b) && a.SequenceEqual(a2) && !a.SequenceEqual(other));
            }
        }

        // ------------------------------------------------------------ determinism

        /// <summary>A lively match in which cover is sure to take a beating.</summary>
        private static MatchSettings Busy => new MatchSettings { Arena = 1, Seed = 1234, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }, Drones = 3 };

        private static void DeterminismChecks(Action<string, bool> check)
        {
            var hashes = new List<ulong>[2];
            Match last = null;
            for (int run = 0; run < 2; run++)
            {
                hashes[run] = new List<ulong>();
                Match m = MatchSetup.Build(Busy);
                while (!m.IsOver) { m.Step(); if (m.Tick % 20 == 0 || m.IsOver) hashes[run].Add(m.StateHash()); }
                last = m;
            }
            int hits = last.Events.Count(e => e.Type == SimEventType.CoverHit), gone = last.Events.Count(e => e.Type == SimEventType.CoverDestroyed);
            int rebuilds = last.Robots.Sum(r => ((Navigator)r.Nav).Rebuilds);
            check($"two runs of a match with breaking cover are identical all the way ({hashes[0].Count} state hashes; {hits} cover hits, {gone} of {last.CoverChunks.Count} chunks destroyed, {rebuilds} route-map rebuilds)",
                hashes[0].SequenceEqual(hashes[1]) && gone > 0 && gone == last.CoverChunksDestroyed && rebuilds > 0);

            Match x = MatchSetup.Build(Busy), y = MatchSetup.Build(Busy);
            bool same = x.StateHash() == y.StateHash();
            y.CoverField.Damage(7, 5f, out _);
            check("the state hash covers cover: it differs when one chunk's health differs", same && x.StateHash() != y.StateHash());
        }

        // ------------------------------------------------------------ the network mirror

        private static void MirrorChecks(Action<string, bool> check)
        {
            Match local = MatchSetup.Build(Busy);
            var start = new MatchStartInfo
            {
                RoomId = "TEST", Settings = Busy, Names = local.Robots.Select(r => r.Name).ToArray(), Chassis = local.Robots.Select(r => r.Chassis).ToArray(), Teams = local.Robots.Select(r => r.Team).ToArray(),
            };
            var frames = new List<Frame> { Frame.Capture(local, 0) };
            var coverAt = new Dictionary<int, float[]> { [0] = local.CoverChunks.Select(k => k.Health).ToArray() };
            var liveAt = new Dictionary<int, ArenaRect[]> { [0] = local.Cover.ToArray() };
            int sent = local.Events.Count;
            while (!local.IsOver)
            {
                local.Step();
                if (local.Tick % 3 == 0 || local.IsOver)
                {
                    frames.Add(Frame.Capture(local, sent)); sent = local.Events.Count;
                    coverAt[local.Tick] = local.CoverChunks.Select(k => k.Health).ToArray();
                    liveAt[local.Tick] = local.Cover.ToArray();
                }
            }

            // Over the wire and back: the same frame, and the same bytes again.
            bool codec = true;
            foreach (Frame f in frames)
            {
                byte[] bytes = Codec.FrameMessage(f);
                Frame back = Codec.ReadFrame(Codec.Body(bytes));
                codec &= back.Cover.Length == f.Cover.Length && back.Cover.Select(BitConverter.SingleToInt32Bits).SequenceEqual(f.Cover.Select(BitConverter.SingleToInt32Bits))
                    && Codec.FrameMessage(back).AsSpan().SequenceEqual(bytes);
            }
            check($"frames carry every chunk's exact health and decode-encode to the same bytes ({frames.Count} frames, {frames[0].Cover.Length} chunks)", codec && frames[0].Cover.Length == local.CoverChunks.Count);

            bool Same(MatchMirror mm) => !coverAt.TryGetValue(mm.Match.Tick, out float[] want)
                || (mm.Match.CoverChunks.Select(k => k.Health).SequenceEqual(want) && mm.Match.Cover.SequenceEqual(liveAt[mm.Match.Tick]) && mm.Match.CoverChunks.Count == want.Length);

            var mirror = new MatchMirror(start);
            foreach (Frame f in frames) mirror.Push(f);
            bool exact = Same(mirror);
            int compared = 1;
            while (mirror.Advance()) if (coverAt.ContainsKey(mirror.Match.Tick)) { exact &= Same(mirror); compared++; }
            check($"a mirror fed the stream has the local match's cover on every frame: chunk health and the live rectangles ({compared} frames, {local.CoverChunksDestroyed} chunks destroyed)",
                exact && compared == frames.Count && local.CoverChunksDestroyed > 0);

            // Someone who joins after chunks have already gone.
            int firstGone = local.Events.First(e => e.Type == SimEventType.CoverDestroyed).Tick;
            int from = frames.FindIndex(f => f.Tick > firstGone + 30);
            var late = new MatchMirror(start);
            late.Push(frames[from]);
            CoverChunk dead = late.Match.CoverChunks.FirstOrDefault(k => !k.Alive);
            bool lateOk = Same(late) && dead != null && late.Match.Cover.Count < late.Match.CoverChunks.Count
                && !late.Match.BlockedByCover(dead.Rect.Center, dead.Rect.Center + new Vec2(0.5f, 0.5f));
            foreach (Frame f in frames.Skip(from + 1)) late.Push(f);
            while (late.Advance()) if (coverAt.ContainsKey(late.Match.Tick)) lateOk &= Same(late);
            check($"a mid-match joiner's mirror has the right cover from its first frame (joined at tick {frames[from].Tick}, {frames[from].Cover.Count(h => h == 0f)} chunks already gone)", lateOk);
        }

        // ------------------------------------------------------------ bots and the coach's report

        private static void BotChecks(Action<string, bool> check)
        {
            Match m = MatchSetup.Build(Busy);
            m.RunToEnd();
            string report = MatchSummary.Build(m, 0, "Crossroads");
            string line = report.Split('\n').FirstOrDefault(l => l.StartsWith("Cover destroyed:")) ?? "";
            check($"the coach's match report says how much cover was destroyed (\"{line.Trim().Split('.')[0]}\")",
                line.Contains($"{m.CoverChunksDestroyed} of {m.CoverChunks.Count} chunks") && report.Contains($"{m.Config.Cover.Count} cover blocks in {m.CoverChunks.Count} destructible chunks"));

            // The sample bots, compiled in the sandbox, stay inside their operation budget on every arena while cover breaks.
            int overruns = 0, errors = 0, matches = 0, gone = 0;
            foreach (string name in new[] { "Skirmisher", "Brawler", "Dart", "Titan", "Sniper" })
            {
                Coachbots.Coach.CompileResult cr = Coachbots.Coach.BotCompiler.Compile(Coachbots.Coach.BotSources.Sample(name));
                if (!cr.Success) { errors++; continue; }
                LoadedBot lb = LoadedBot.Load(cr.Assembly, cr.BotTypeName);
                for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
                {
                    var cfg = new ArenaConfig();
                    ArenaLayouts.All[arena].ApplyTo(cfg);
                    var match = new Match(cfg, 40 + arena, lb.Create(), new Titan());
                    match.RunToEnd();
                    matches++;
                    overruns += match.Robots[0].BudgetOverruns;
                    errors += match.Events.Count(e => e.Type == SimEventType.BotError && e.Value == 0f);
                    gone += match.CoverChunksDestroyed;
                }
            }
            check($"sandboxed sample bots stay within their operation budget on every arena with destructible cover ({matches} matches, {gone} chunks destroyed, {overruns} overruns)", overruns == 0 && errors == 0);
        }

        // ------------------------------------------------------------ sample bots shoot away cover the enemy hides behind

        private static IBot Sample(string name) => name switch
        {
            "Brawler" => new Brawler(), "Skirmisher" => new Skirmisher(), "Dart" => new Dart(), "Titan" => new Titan(), _ => (IBot)new Sniper(),
        };

        /// <summary>
        /// A 60 x 300 wall (five chunks). Robot 0 at (450, 450) with both treads shot off, so it can't drive round;
        /// robot 1 sits idle at (900, 450), straight behind the middle chunk (index 2).
        /// </summary>
        private static Match WallDuel(IBot bot, float energy, float chunkHealth = 90f, bool radarThroughCover = true)
        {
            ArenaConfig cfg = OneBlock(new CoverSpec(700f, 300f, 760f, 600f), new Vec2(450f, 450f), new Vec2(900f, 450f));
            cfg.CoverChunkHealth = chunkHealth; cfg.RadarSeesThroughCover = radarThroughCover;
            var m = new Match(cfg, 11, bot, new Idle());
            m.Robots[0].Part(PartId.TreadLeft).Health = 0f; m.Robots[0].Part(PartId.TreadRight).Health = 0f;
            m.Robots[0].Energy = energy;
            return m;
        }

        private static List<SimEvent> ShotsBy0(Match m, int fromEvent = 0) =>
            m.Events.Skip(fromEvent).Where(e => e.Type == SimEventType.Fired && e.Robot == 0).ToList();

        /// <summary>Steps until robot 0 has the enemy on radar; returns that tick.</summary>
        private static int UntilContact(Match m)
        {
            while (m.Robots[0].ContactsThisTick.Count == 0 && m.Tick < 600) m.Step();
            return m.Tick;
        }

        private static void ShootCoverChecks(Action<string, bool> check)
        {
            Console.WriteLine("== sample bots shoot away cover the enemy hides behind");
            const float T = 60f;

            // (a) Who starts, and when: Brawler and Titan after 1 s of a blocked shot with the enemy on radar, Skirmisher and Dart after 2 s.
            foreach ((string name, float wait) in new[] { ("Brawler", 1f), ("Titan", 1f), ("Skirmisher", 2f), ("Dart", 2f) })
            {
                Match m = WallDuel(Sample(name), 100f);
                int contact = UntilContact(m);
                while (ShotsBy0(m).Count == 0 && m.Tick < contact + 12 * 60) m.Step();
                float waited = (m.Tick - contact) / T;
                while (!m.Events.Any(e => e.Type == SimEventType.CoverHit) && m.Tick < contact + 14 * 60) m.Step();
                SimEvent first = m.Events.FirstOrDefault(e => e.Type == SimEventType.CoverHit);
                check($"{name} starts shooting the chunk on the line to the hidden enemy after {wait:0} s of a blocked shot (waited {waited:0.00} s, first hit on chunk {first?.Value2:0})",
                    waited >= wait - 0.05f && waited <= wait + 0.35f && first != null && first.Robot == 0 && first.Value2 == 2f);

                // (b, d) The chunk goes, the bot stops shooting cover and hits the enemy through the hole, turret already on it.
                while (m.CoverChunks[2].Alive && m.Tick < 40 * 60) m.Step();
                int goneTick = m.Tick, goneEvents = m.Events.Count;
                Robot me = m.Robots[0], foe = m.Robots[1];
                float turretOff = MathF.Abs(ArenaMath.AngleDelta(me.TurretHeading, ArenaMath.AngleTo(me.Position, foe.Position)));
                for (int i = 0; i < 6 * 60 && !m.IsOver; i++) m.Step();
                var after = m.Events.Skip(goneEvents).ToList();
                SimEvent hit = after.FirstOrDefault(e => (e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet) && e.Robot == 1 && e.OtherRobot == 0);
                int strays = after.Count(e => e.Type == SimEventType.CoverHit);
                check($"{name}: the chunk is destroyed ({goneTick / T:0.0} s), then it shoots the enemy through the hole and leaves the cover alone " +
                      $"(turret {turretOff:0.0} deg off the enemy when the hole opened, first hit {(hit == null ? -1f : (hit.Tick - goneTick) / T):0.00} s later, {strays} more cover hits)",
                    !m.CoverChunks[2].Alive && m.CoverChunks.Count(k => k.Alive) == 4 && hit != null && hit.Tick - goneTick < 1.5f * T && turretOff < 4f && strays == 0
                    && m.CoverChunks.Where(k => k.Index != 2).All(k => k.Health == k.MaxHealth));
            }

            // Sniper never does, however long the enemy hides.
            {
                Match m = WallDuel(new Sniper(), 100f);
                int contact = UntilContact(m), seen = 0, ticks = 0;
                for (int i = 0; i < 20 * 60; i++) { m.Step(); ticks++; if (m.Robots[0].ContactsThisTick.Count > 0) seen++; }
                check($"Sniper never shoots cover: 20 s with the enemy on radar behind the wall ({seen * 100 / ticks}% of ticks), {ShotsBy0(m).Count} shots",
                    contact < 600 && seen > ticks * 0.9f && ShotsBy0(m).Count == 0 && m.CoverChunks.All(k => k.Health == k.MaxHealth));
            }

            // (b) Contact lost (radar destroyed mid-barrage): it stops, though the wall still stands.
            foreach (string name in new[] { "Brawler", "Titan", "Skirmisher", "Dart" })
            {
                Match m = WallDuel(Sample(name), 100f, chunkHealth: 5000f);
                int contact = UntilContact(m);
                for (int i = 0; i < 7 * 60; i++) m.Step();
                int before = ShotsBy0(m).Count;
                m.Robots[0].Part(PartId.Radar).Health = 0f;
                int blindAt = m.Tick, mark = m.Events.Count;
                for (int i = 0; i < 8 * 60; i++) m.Step();
                List<SimEvent> late = ShotsBy0(m, mark);
                float lastShot = late.Count == 0 ? 0f : (late[late.Count - 1].Tick - blindAt) / T;
                check($"{name} stops shooting cover when it loses the enemy ({before} shots with contact; after the radar dies {late.Count} more, the last {lastShot:0.00} s later)",
                    before > 0 && lastShot <= 0.45f);
            }

            // No contact, no cover shooting: with radar that can't see through cover the hidden enemy is never on radar.
            {
                Match m = WallDuel(new Brawler(), 100f, radarThroughCover: false);
                for (int i = 0; i < 12 * 60; i++) m.Step();
                check($"with radar blocked by cover the hidden enemy is never on radar, so Brawler never shoots the wall ({ShotsBy0(m).Count} shots)", ShotsBy0(m).Count == 0);
            }

            // (c) Weapons: the machine gun always; the main gun only at 60% energy or more.
            {
                Match low = WallDuel(new Brawler(), 59f);
                while (low.CoverChunks[2].Alive && low.Tick < 30 * 60) low.Step();
                var lowShots = low.Events.Where(e => e.Type == SimEventType.CoverHit).ToList();
                check($"Brawler below 60% energy chews the chunk down with the machine gun alone ({lowShots.Count} machine-gun hits, energy {low.Robots[0].Energy:0})",
                    !low.CoverChunks[2].Alive && lowShots.Count == HitsToKill(low.Config, low.Config.MachineGun) && lowShots.All(e => e.Weapon == WeaponType.MachineGun));

                // A very tough wall, starting at 70 energy: main-gun shots at 70, 67, 64 and 61, then machine gun only.
                Match m = WallDuel(new Brawler(), 70f, chunkHealth: 5000f);
                bool onlyAbove = true; int main = 0, mgAfter = 0;
                for (int i = 0; i < 16 * 60; i++)
                {
                    float energy = m.Robots[0].Energy; int mark = m.Events.Count;
                    m.Step();
                    foreach (SimEvent e in ShotsBy0(m, mark))
                    {
                        if (e.Weapon == WeaponType.MainGun) { main++; onlyAbove &= energy >= 60f; }
                        else if (energy < 60f) mgAfter++;
                    }
                }
                check($"Brawler adds main-gun shots on cover only at 60% energy or more ({main} main-gun shots from 70 energy, left with {m.Robots[0].Energy:0}; {mgAfter} machine-gun shots after that)",
                    main == 4 && onlyAbove && mgAfter > 50 && m.Robots[0].Energy >= 57f && m.Robots[0].Energy < 60f);

                // Titan has no machine gun: below the threshold it holds fire, above it uses its main guns.
                Match titanLow = WallDuel(new Titan(), 59f);
                for (int i = 0; i < 12 * 60; i++) titanLow.Step();
                Match titan = WallDuel(new Titan(), 70f, chunkHealth: 5000f);
                for (int i = 0; i < 16 * 60; i++) titan.Step();
                List<SimEvent> ts = ShotsBy0(titan);
                check($"Titan (no machine gun) holds fire on cover below 60% energy ({ShotsBy0(titanLow).Count} shots at 59) and stops at the threshold ({ts.Count} main-gun shots from 70 energy, left with {titan.Robots[0].Energy:0.0})",
                    ShotsBy0(titanLow).Count == 0 && ts.Count > 0 && ts.All(e => e.Weapon == WeaponType.MainGun) && titan.Robots[0].Energy < 60f && titan.Robots[0].Energy >= 60f - titan.Robots[0].MainGunEnergyCost * 2f);
            }

            // (d) Free to drive, but the enemy sits behind a wall right across the arena: the only way to it is through.
            // (Titan and Skirmisher aren't checked here: with no firing spot anywhere they go off searching, as before.)
            foreach (string name in new[] { "Brawler", "Dart" })
            {
                ArenaConfig cfg = OneBlock(new CoverSpec(770f, 0f, 830f, 900f), new Vec2(450f, 450f), new Vec2(1000f, 450f));
                cfg.RadarSeesThroughCover = true; // this is about shooting through, so the bot must know the enemy is there
                var m = new Match(cfg, 21, Sample(name), new Idle());
                m.RunToEnd();
                int hits = m.Events.Count(e => e.Type == SimEventType.Hit && e.Robot == 1 && e.OtherRobot == 0);
                check($"{name}, free to drive, with the enemy behind a wall right across the arena: shoots through it and hits the enemy " +
                      $"({m.CoverChunksDestroyed} chunks destroyed, {hits} hits, {m.Result.Reason} at {m.Result.Seconds:0}s)",
                    m.CoverChunksDestroyed >= 1 && hits >= 20 && m.Result.Winner == 0);
            }

            // Orders: a bot hiding on the coach's retreat order must not shoot away the cover it is hiding behind.
            // (Its front hull is badly hurt and repairs crawl, so it stays under the line for the whole check; repairing doesn't
            // block firing here, and it has energy for the main gun. A retreat with nothing left to repair ends by itself.)
            {
                ArenaConfig cfg = OneBlock(new CoverSpec(700f, 300f, 760f, 600f), new Vec2(450f, 450f), new Vec2(900f, 450f));
                cfg.StartEnergy = 100f; cfg.RepairRate = 0.2f; cfg.RepairBlocksFiring = false;
                cfg.RadarSeesThroughCover = true; // the enemy must stay on radar for the temptation to shoot to be real
                var m = new Match(cfg, 31, new Brawler(), new Idle());
                m.Robots[0].Part(PartId.FrontHull).Health *= 0.3f;
                m.GiveOrders(0, new CoachOrders(retreatBelow: 0.95f), out _);
                int hidden = 0, ticks = 20 * 60;
                for (int i = 0; i < ticks; i++) { m.Step(); if (m.BlockedByCover(m.Robots[0].Position, m.Robots[1].Position)) hidden++; }
                check($"a Brawler hiding on a retreat order leaves its own cover alone (hidden {hidden * 100 / ticks}% of 20 s with the enemy on radar, {ShotsBy0(m).Count} shots, {m.CoverChunksDestroyed} chunks destroyed)",
                    hidden > ticks * 0.9f && ShotsBy0(m).Count == 0 && m.CoverChunks.All(k => k.Health == k.MaxHealth));
            }

            // (e) The same code compiled in the sandbox: identical play while shooting cover, and no tick over the operation budget.
            {
                int overruns = 0, errors = 0, matches = 0, gone = 0;
                bool same = true;
                foreach (string name in new[] { "Brawler", "Titan", "Skirmisher", "Dart", "Sniper" })
                {
                    Coachbots.Coach.CompileResult cr = Coachbots.Coach.BotCompiler.Compile(Coachbots.Coach.BotSources.Sample(name));
                    if (!cr.Success) { errors++; Console.WriteLine("    " + name + ": " + string.Join(" | ", cr.Errors)); continue; }
                    LoadedBot lb = LoadedBot.Load(cr.Assembly, cr.BotTypeName);
                    Match native = WallDuel(Sample(name), 100f), boxed = WallDuel(lb.Create(), 100f), again = WallDuel(Sample(name), 100f);
                    for (int i = 0; i < 12 * 60; i++) { native.Step(); boxed.Step(); again.Step(); }
                    same &= native.StateHash() == boxed.StateHash() && native.StateHash() == again.StateHash();
                    overruns += boxed.Robots[0].BudgetOverruns;
                    foreach (string foe in new[] { "Sniper", "Brawler" })
                        for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
                        {
                            var cfg = new ArenaConfig();
                            ArenaLayouts.All[arena].ApplyTo(cfg);
                            var match = new Match(cfg, 60 + arena, lb.Create(), Sample(foe));
                            match.RunToEnd();
                            matches++;
                            overruns += match.Robots[0].BudgetOverruns;
                            errors += match.Events.Count(e => e.Type == SimEventType.BotError && e.Value == 0f);
                            gone += match.CoverChunksDestroyed;
                        }
                }
                check("sandboxed sample bots shoot cover exactly like the native ones, and the same every run (wall set-up, state hash after 12 s)", same && errors == 0);
                check($"all five samples compile in the sandbox and never overrun the operation budget ({matches} matches on every arena plus the wall set-ups, {gone} chunks destroyed, {overruns} overruns)",
                    overruns == 0 && errors == 0);
            }
        }

        // ------------------------------------------------------------ speed and frame size

        /// <summary>Speed of whole matches and the size of streamed frames. Printed, so changes can be compared run to run.</summary>
        public static void Measure(Action<string, bool> check)
        {
            Console.WriteLine("== cover: speed and frame size");
            string[] names = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };
            long ticks = 0;
            int matches = 0, rebuilds = 0, gone = 0;
            float seconds = 0f;
            // Warm up the JIT, then time every pairing on every arena.
            MatchSetup.Build(new MatchSettings { Arena = 1, Seed = 5, Bots = new[] { "Brawler", "Sniper" } }).RunToEnd();
            var clock = Stopwatch.StartNew();
            for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
                for (int a = 0; a < names.Length; a++)
                    for (int b = a + 1; b < names.Length; b++)
                    {
                        Match m = MatchSetup.Build(new MatchSettings { Arena = arena, Seed = 900 + a, Bots = new[] { names[a], names[b] } });
                        m.RunToEnd();
                        ticks += m.Tick; matches++; seconds += m.Time;
                        rebuilds += m.Robots.Sum(r => ((Navigator)r.Nav).Rebuilds); gone += m.CoverChunksDestroyed;
                    }
            double duel = ticks / clock.Elapsed.TotalSeconds;
            ticks = 0; clock.Restart();
            for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
            {
                Match m = MatchSetup.Build(new MatchSettings { Arena = arena, Seed = 77 + arena, Bots = new[] { "Dart", "Titan", "Skirmisher", "Sniper" }, Drones = 6 });
                m.RunToEnd();
                ticks += m.Tick;
            }
            double four = ticks / clock.Elapsed.TotalSeconds;
            Console.WriteLine($"   speed: 1v1 {duel:0} ticks/s over {matches} matches (avg {seconds / matches:0.0}s, {gone} chunks destroyed, {rebuilds} route-map rebuilds); 4 robots + 6 drones {four:0} ticks/s over {ArenaLayouts.All.Count} matches");
            check("matches run far faster than real time (over 20x)", duel > 1200 && four > 1200);

            // What rebuilding a route map costs, on the arena with the most cover, half of it shot away.
            {
                var cfg = new ArenaConfig();
                ArenaLayouts.All.First(a => a.Name == "Crossroads").ApplyTo(cfg);
                var m = new Match(cfg, 1, new Brawler(), new Brawler());
                var rng = new Random(3);
                for (int i = 0; i < 18; i++) { List<CoverChunk> alive = m.CoverChunks.Where(k => k.Alive).ToList(); m.CoverField.Damage(alive[rng.Next(alive.Count)].Index, 1e9f, out _); }
                var variety = new NavVariety(cfg, 5);
                new NavGraph(cfg, m.CoverField.Solid, m.CoverField.SolidCornerKeys, variety);
                const int n = 200;
                clock.Restart();
                int nodes = 0;
                for (int i = 0; i < n; i++) nodes = new NavGraph(cfg, m.CoverField.Solid, m.CoverField.SolidCornerKeys, variety).StaticNodeCount;
                double ms = clock.Elapsed.TotalMilliseconds / n;
                Console.WriteLine($"   route map rebuild: {ms:0.000} ms on Crossroads with 18 of 36 chunks gone ({m.CoverField.Solid.Length} rectangles, {nodes} waypoints)");
                check($"rebuilding a route map is cheap ({ms:0.000} ms, under a tenth of a 16.7 ms tick)", ms < 1.67);
            }

            var sets = new[]
            {
                new MatchSettings { Arena = 0, Seed = 42, Bots = new[] { "Brawler", "Sniper" } },
                new MatchSettings { Arena = 1, Seed = 9, Bots = new[] { "Dart", "Skirmisher" } },
                new MatchSettings { Arena = 1, Seed = 1234, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }, Drones = 3 },
                new MatchSettings { Arena = 4, Seed = 7, Bots = new[] { "Dart", "Titan", "Skirmisher", "Brawler" }, Teams = true, Drones = 6 },
            };
            int worst = 0;
            foreach (MatchSettings s in sets)
            {
                Match m = MatchSetup.Build(s);
                var sizes = new List<int> { Codec.FrameMessage(Frame.Capture(m, 0)).Length };
                int sent = m.Events.Count;
                while (!m.IsOver)
                {
                    m.Step();
                    if (m.Tick % 3 == 0 || m.IsOver) { sizes.Add(Codec.FrameMessage(Frame.Capture(m, sent)).Length); sent = m.Events.Count; }
                }
                sizes.Sort();
                worst = Math.Max(worst, sizes[sizes.Count - 1]);
                Console.WriteLine($"   frames: {ArenaLayouts.All[s.Arena].Name}, {s.Bots.Length} robots, {s.Drones} drones: median {sizes[sizes.Count / 2]} bytes, average {sizes.Average():0}, peak {sizes[sizes.Count - 1]} ({sizes.Count} frames, {sizes.Sum(x => (long)x) / Math.Max(1f, m.Time) / 1024f:0.0} KB/s; {m.Events.Count(e => e.Type == SimEventType.CoverHit)} cover hits)");
            }
            check($"frames stay small (peak {worst} bytes)", worst < 6000);
        }
    }
}
