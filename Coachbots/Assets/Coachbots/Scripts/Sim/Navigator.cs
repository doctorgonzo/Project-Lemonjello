using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// One robot's route variety for a match (seeded, so a seed always replays the same): how far out each corner
    /// waypoint sits, the cost factor of each link, and the sideways swing on long runs. It outlives the route map,
    /// which is rebuilt whenever cover is destroyed: a corner or link that is still there keeps its numbers, so routes
    /// around untouched cover don't change when a chunk dies somewhere else.
    /// The map of the untouched arena draws its numbers in order from the seed's random stream. Corners and links that
    /// only appear once cover has broken get theirs from the seed and the corner's own key, so the result depends only
    /// on which chunks stand, not on when the map was rebuilt.
    /// </summary>
    internal sealed class NavVariety
    {
        private readonly DeterministicRandom _rng;
        private readonly int _seed;
        private readonly float _wideMax, _costVariety;
        private readonly Dictionary<int, float> _corner = new Dictionary<int, float>();
        private readonly Dictionary<long, float> _weight = new Dictionary<long, float>();
        private bool _frozen;
        /// <summary>This robot's sideways swing on long straight runs, in units (signed; fixed for the match).</summary>
        public readonly float Wander;

        public NavVariety(ArenaConfig c, int seed)
        {
            _seed = seed;
            _rng = new DeterministicRandom(seed);
            _wideMax = Math.Max(0f, c.NavCornerVariety);
            _costVariety = ArenaMath.Clamp(c.NavRouteVariety, 0f, 1f);
            Wander = Math.Max(0f, c.NavWander) * _rng.NextSigned();
        }

        /// <summary>Called once the first map (the untouched arena) is built: later corners and links are keyed.</summary>
        public void Freeze() => _frozen = true;

        /// <summary>Extra distance a corner waypoint sits out from cover. <paramref name="key"/> names the corner (see CoverField.SolidCornerKeys).</summary>
        public float Corner(int key)
        {
            if (_corner.TryGetValue(key, out float v)) return v;
            if (_frozen) return new DeterministicRandom(unchecked(_seed * 486187739 + key * 16777619 + 1)).Range(0f, _wideMax);
            v = _rng.Range(0f, _wideMax);
            _corner[key] = v;
            return v;
        }

        /// <summary>Cost factor of the link between two corner waypoints (same either way round).</summary>
        public float Weight(int keyA, int keyB)
        {
            int lo = Math.Min(keyA, keyB), hi = Math.Max(keyA, keyB);
            long pair = ((long)lo << 32) | (uint)hi;
            if (_weight.TryGetValue(pair, out float v)) return v;
            if (_frozen) return 1f + _costVariety * new DeterministicRandom(unchecked((_seed * 31 + lo) * 486187739 + hi * 16777619 + 7)).NextFloat();
            v = 1f + _costVariety * _rng.NextFloat();
            _weight[pair] = v;
            return v;
        }
    }

    /// <summary>
    /// The arena's route map for the cover standing right now (rebuilt when a chunk is destroyed, see Navigator).
    /// Every cover rectangle is grown by the robot's clearance,
    /// and the grown corners become waypoints; two waypoints connect when a robot can drive straight between
    /// them. Routes are shortest paths over that graph (A*), so they hug corners and never miss a gap a robot fits.
    /// Each robot gets its own copy, varied a little per match (see NavVariety):
    /// corner waypoints sit a random bit further out, and each link's cost is scaled by a random factor, so
    /// near-equal routes (left or right round a pillar) don't always go the same way.
    /// </summary>
    internal sealed class NavGraph
    {
        private const float CornerOffset = 1f;   // waypoints sit just outside the grown boxes
        private const float EdgeShrink = 0.5f;   // so routes may run along a grown box's edge

        public readonly float Clearance;
        private readonly ArenaRect[] _raw;
        private readonly ArenaRect[] _grown;
        private readonly float _minX, _minY, _maxX, _maxY;
        private readonly List<Vec2> _nodes = new List<Vec2>();
        private readonly List<int> _nodeKeys = new List<int>();
        private readonly bool[,] _vis;
        private readonly float[,] _weight;
        /// <summary>This robot's sideways swing on long straight runs, in units (signed; fixed for the match).</summary>
        public readonly float Wander;

        /// <param name="cover">The standing cover as merged rectangles (CoverField.Solid).</param>
        /// <param name="cornerKeys">Four per rectangle (CoverField.SolidCornerKeys).</param>
        public NavGraph(ArenaConfig c, IReadOnlyList<ArenaRect> cover, IReadOnlyList<int> cornerKeys, NavVariety variety)
        {
            Wander = variety.Wander;
            Clearance = c.CollisionRadius + c.NavClearanceMargin;
            _raw = new ArenaRect[cover.Count];
            _grown = new ArenaRect[cover.Count];
            for (int i = 0; i < cover.Count; i++)
            {
                _raw[i] = cover[i];
                _grown[i] = new ArenaRect(cover[i].MinX - Clearance, cover[i].MinY - Clearance, cover[i].MaxX + Clearance, cover[i].MaxY + Clearance);
            }
            _minX = Clearance; _minY = Clearance; _maxX = c.ArenaWidth - Clearance; _maxY = c.ArenaHeight - Clearance;

            for (int i = 0; i < _grown.Length; i++)
            {
                // Each corner sits CornerOffset outside the grown box, plus a random extra (both axes, so it stays diagonal).
                ArenaRect g = _grown[i];
                int k0 = cornerKeys[i * 4], k1 = cornerKeys[i * 4 + 1], k2 = cornerKeys[i * 4 + 2], k3 = cornerKeys[i * 4 + 3];
                AddCorner(g.MinX, g.MinY, -1f, -1f, CornerOffset + variety.Corner(k0), k0);
                AddCorner(g.MaxX, g.MinY, 1f, -1f, CornerOffset + variety.Corner(k1), k1);
                AddCorner(g.MaxX, g.MaxY, 1f, 1f, CornerOffset + variety.Corner(k2), k2);
                AddCorner(g.MinX, g.MaxY, -1f, 1f, CornerOffset + variety.Corner(k3), k3);
            }
            int n = _nodes.Count;
            _vis = new bool[n, n];
            _weight = new float[n, n];
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    _vis[i, j] = _vis[j, i] = Visible(_nodes[i], _nodes[j], null);
                    _weight[i, j] = _weight[j, i] = variety.Weight(_nodeKeys[i], _nodeKeys[j]);
                }
            variety.Freeze();
        }

        /// <summary>Adds a corner waypoint pushed out by <paramref name="o"/>; falls back to the tight spot if that isn't free.</summary>
        private void AddCorner(float x, float y, float sx, float sy, float o, int key)
        {
            var wide = new Vec2(x + sx * o, y + sy * o);
            if (IsFree(wide, null)) { _nodes.Add(wide); _nodeKeys.Add(key); return; }
            var tight = new Vec2(x + sx * CornerOffset, y + sy * CornerOffset);
            if (IsFree(tight, null)) { _nodes.Add(tight); _nodeKeys.Add(key); }
        }

        public int StaticNodeCount => _nodes.Count;

        // ------------------------------------------------------------ geometry

        public bool InBounds(Vec2 p) => p.X >= _minX && p.X <= _maxX && p.Y >= _minY && p.Y <= _maxY;

        public bool IsFree(Vec2 p, ArenaRect? extra)
        {
            if (!InBounds(p)) return false;
            foreach (ArenaRect g in _grown) if (Inside(g, p)) return false;
            return !(extra.HasValue && Inside(extra.Value, p));
        }

        private static bool Inside(ArenaRect r, Vec2 p) => p.X > r.MinX && p.X < r.MaxX && p.Y > r.MinY && p.Y < r.MaxY;

        /// <summary>True if a robot can drive straight from a to b without touching cover (or the extra box).</summary>
        public bool Visible(Vec2 a, Vec2 b, ArenaRect? extra)
        {
            Vec2 d = b - a;
            foreach (ArenaRect g in _grown)
                if (Blocks(g, a, d)) return false;
            return !(extra.HasValue && Blocks(extra.Value, a, d));
        }

        private static bool Blocks(ArenaRect g, Vec2 a, Vec2 d)
        {
            float s = EdgeShrink;
            return Geometry.SegmentVsBox(a, d, g.MinX + s, g.MinY + s, g.MaxX - s, g.MaxY - s, out float t, out _) && t < 1f;
        }

        /// <summary>True if no standing cover sits on the straight line (what stops shots).</summary>
        public bool ShotClear(Vec2 a, Vec2 b)
        {
            Vec2 d = b - a;
            foreach (ArenaRect r in _raw)
                if (Geometry.SegmentVsBox(a, d, r.MinX, r.MinY, r.MaxX, r.MaxY, out float t, out _) && t < 1f) return false;
            return true;
        }

        /// <summary>The nearest point a robot fits at: pushed out of grown cover and in from the walls.</summary>
        public Vec2 NearestFree(Vec2 p, ArenaRect? extra)
        {
            Vec2 from = p;
            for (int pass = 0; pass < 6; pass++)
            {
                p = new Vec2(ArenaMath.Clamp(p.X, _minX, _maxX), ArenaMath.Clamp(p.Y, _minY, _maxY));
                bool moved = false;
                foreach (ArenaRect g in _grown) if (Inside(g, p)) { p = PushOut(g, p); moved = true; }
                if (extra.HasValue && Inside(extra.Value, p)) { p = PushOut(extra.Value, p); moved = true; }
                if (!moved) break;
            }
            p = new Vec2(ArenaMath.Clamp(p.X, _minX, _maxX), ArenaMath.Clamp(p.Y, _minY, _maxY));
            return IsFree(p, extra) ? p : NearestFreeSearch(from, p, extra);
        }

        /// <summary>
        /// For points deep in a broken block, where the leftover rectangles overlap once grown and pushing out of one
        /// lands in the next: tries every crossing of the lines just outside the rectangles' sides (and through the
        /// point itself) and takes the nearest one a robot fits at.
        /// </summary>
        private Vec2 NearestFreeSearch(Vec2 from, Vec2 fallback, ArenaRect? extra)
        {
            int n = _grown.Length + (extra.HasValue ? 1 : 0);
            var xs = new float[2 * n + 1];
            var ys = new float[2 * n + 1];
            xs[0] = ArenaMath.Clamp(from.X, _minX, _maxX); ys[0] = ArenaMath.Clamp(from.Y, _minY, _maxY);
            for (int i = 0; i < n; i++)
            {
                ArenaRect g = i < _grown.Length ? _grown[i] : extra.Value;
                xs[1 + 2 * i] = ArenaMath.Clamp(g.MinX - CornerOffset, _minX, _maxX); xs[2 + 2 * i] = ArenaMath.Clamp(g.MaxX + CornerOffset, _minX, _maxX);
                ys[1 + 2 * i] = ArenaMath.Clamp(g.MinY - CornerOffset, _minY, _maxY); ys[2 + 2 * i] = ArenaMath.Clamp(g.MaxY + CornerOffset, _minY, _maxY);
            }
            Vec2 best = fallback;
            float bestD = float.MaxValue;
            foreach (float x in xs)
                foreach (float y in ys)
                {
                    var q = new Vec2(x, y);
                    float d = (q - from).LengthSquared;
                    if (d < bestD && IsFree(q, extra)) { bestD = d; best = q; }
                }
            return best;
        }

        private static Vec2 PushOut(ArenaRect g, Vec2 p)
        {
            float o = CornerOffset;
            float left = p.X - g.MinX, right = g.MaxX - p.X, down = p.Y - g.MinY, up = g.MaxY - p.Y;
            float m = Math.Min(Math.Min(left, right), Math.Min(down, up));
            if (m == left) return new Vec2(g.MinX - o, p.Y);
            if (m == right) return new Vec2(g.MaxX + o, p.Y);
            if (m == down) return new Vec2(p.X, g.MinY - o);
            return new Vec2(p.X, g.MaxY + o);
        }

        /// <summary>Points just outside a cover block's grown outline, for cover searches.</summary>
        public IEnumerable<Vec2> PerimeterSamples()
        {
            float o = CornerOffset + 2f;
            foreach (ArenaRect g in _grown)
            {
                float x0 = g.MinX - o, x1 = g.MaxX + o, y0 = g.MinY - o, y1 = g.MaxY + o;
                for (int k = 0; k <= 4; k++)
                {
                    float f = k / 4f;
                    yield return new Vec2(x0 + (x1 - x0) * f, y0);
                    yield return new Vec2(x0 + (x1 - x0) * f, y1);
                    if (k > 0 && k < 4)
                    {
                        yield return new Vec2(x0, y0 + (y1 - y0) * f);
                        yield return new Vec2(x1, y0 + (y1 - y0) * f);
                    }
                }
            }
        }

        // ------------------------------------------------------------ search

        /// <summary>
        /// Working graph for one query: the static waypoints (minus any inside the extra box), the extra box's
        /// corners, and the start. Distances from the start by Dijkstra, with an optional edge cost.
        /// </summary>
        public sealed class Search
        {
            public readonly List<Vec2> Nodes = new List<Vec2>();
            public float[] Dist;
            public int[] Prev;
            public Vec2 Start;
            public ArenaRect? Extra;
            internal int[] StaticIndex; // index into the static graph, or -1
        }

        public Search From(Vec2 start, ArenaRect? extra, Func<Vec2, Vec2, float> edgeCost = null)
        {
            var s = new Search { Start = start, Extra = extra };
            var idx = new List<int>();
            s.Nodes.Add(start); idx.Add(-1);
            for (int i = 0; i < _nodes.Count; i++)
                if (!extra.HasValue || !Inside(extra.Value, _nodes[i])) { s.Nodes.Add(_nodes[i]); idx.Add(i); }
            if (extra.HasValue)
            {
                ArenaRect e = extra.Value; float o = CornerOffset;
                foreach (Vec2 p in new[] { new Vec2(e.MinX - o, e.MinY - o), new Vec2(e.MaxX + o, e.MinY - o), new Vec2(e.MaxX + o, e.MaxY + o), new Vec2(e.MinX - o, e.MaxY + o) })
                    if (IsFree(p, null)) { s.Nodes.Add(p); idx.Add(-1); }
            }
            s.StaticIndex = idx.ToArray();

            int n = s.Nodes.Count;
            s.Dist = new float[n];
            s.Prev = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) { s.Dist[i] = float.MaxValue; s.Prev[i] = -1; }
            s.Dist[0] = 0f;
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1; float best = float.MaxValue;
                for (int i = 0; i < n; i++) if (!done[i] && s.Dist[i] < best) { best = s.Dist[i]; u = i; }
                if (u < 0) break;
                done[u] = true;
                for (int v = 0; v < n; v++)
                {
                    if (done[v] || !Connected(s, u, v)) continue;
                    float w = edgeCost != null ? edgeCost(s.Nodes[u], s.Nodes[v]) : Vec2.Distance(s.Nodes[u], s.Nodes[v]);
                    int a = s.StaticIndex[u], b = s.StaticIndex[v];
                    if (a >= 0 && b >= 0) w *= _weight[a, b];
                    if (s.Dist[u] + w < s.Dist[v]) { s.Dist[v] = s.Dist[u] + w; s.Prev[v] = u; }
                }
            }
            return s;
        }

        private bool Connected(Search s, int u, int v)
        {
            int a = s.StaticIndex[u], b = s.StaticIndex[v];
            if (a >= 0 && b >= 0)
            {
                if (!_vis[a, b]) return false;
                return !s.Extra.HasValue || !Blocks(s.Extra.Value, s.Nodes[u], s.Nodes[v] - s.Nodes[u]);
            }
            return Visible(s.Nodes[u], s.Nodes[v], s.Extra);
        }

        /// <summary>Cheapest way from the search's start to a point: through the node it's reached from. -1 if unreachable.</summary>
        public float CostTo(Search s, Vec2 p, out int via, Func<Vec2, Vec2, float> edgeCost = null)
        {
            via = -1; float best = float.MaxValue;
            for (int i = 0; i < s.Nodes.Count; i++)
            {
                if (s.Dist[i] == float.MaxValue) continue;
                float w = edgeCost != null ? edgeCost(s.Nodes[i], p) : Vec2.Distance(s.Nodes[i], p);
                float c = s.Dist[i] + w;
                if (c < best && Visible(s.Nodes[i], p, s.Extra)) { best = c; via = i; }
            }
            return via < 0 ? -1f : best;
        }

        /// <summary>The route from the search's start to a point reached through node <paramref name="via"/>.</summary>
        public List<Vec2> Route(Search s, int via, Vec2 end)
        {
            var pts = new List<Vec2> { end };
            for (int i = via; i > 0; i = s.Prev[i]) pts.Add(s.Nodes[i]);
            pts.Add(s.Start);
            pts.Reverse();
            return pts;
        }
    }

    /// <summary>
    /// One robot's view of the navigation service. Charges each call to the robot's operation budget.
    /// The route map follows the cover as it breaks: when chunks have been destroyed since the map was built, the
    /// next call builds a new one from the cover still standing (nothing is rebuilt for robots that don't ask).
    /// </summary>
    internal sealed class Navigator : INavigation
    {
        private NavGraph _g;
        private int _coverVersion;
        private readonly NavVariety _variety;
        private readonly Robot _r;
        private readonly Match _m;
        /// <summary>Takes operations from the bot's budget; null for built-in bots that aren't sandboxed.</summary>
        internal Action<long> Spend;

        private Vec2 _enemyAt;
        private int _enemySeenTick = -1_000_000;

        internal Navigator(NavVariety variety, Robot r, Match m)
        {
            _variety = variety; _r = r; _m = m;
            Build();
        }

        /// <summary>How many times this robot's route map was rebuilt because cover was destroyed.</summary>
        internal int Rebuilds { get; private set; }

        private void Build()
        {
            CoverField cover = _m.CoverField;
            _g = new NavGraph(_m.Config, cover.Solid, cover.SolidCornerKeys, _variety);
            _coverVersion = cover.Version;
        }

        /// <summary>Makes sure the route map matches the cover standing now. Every query starts here.</summary>
        private void Sync()
        {
            if (_coverVersion == _m.CoverVersion) return;
            Build();
            Rebuilds++;
        }

        /// <summary>Called every tick before the bot thinks: remembers where radar last showed the enemy.</summary>
        internal void Observe()
        {
            foreach (RadarContact c in _r.ContactsThisTick)
                if (c.RobotIndex != _r.Index) { _enemyAt = c.Position; _enemySeenTick = _m.Tick; }
        }

        private void Charge(int ops)
        {
            Spend?.Invoke(ops);
            Sync();
        }

        /// <summary>The box around the last-seen enemy that routes steer around, or null if it's stale or irrelevant.</summary>
        private ArenaRect? EnemyBox(bool avoid, Vec2 start, Vec2 goal)
        {
            if (!avoid || _m.Tick - _enemySeenTick > _m.Config.TickRate) return null;
            float h = _g.Clearance + _m.Config.CollisionRadius;
            var box = new ArenaRect(_enemyAt.X - h, _enemyAt.Y - h, _enemyAt.X + h, _enemyAt.Y + h);
            // Can't steer around something we're already touching, or that's where we're going.
            if (box.Contains(start) || box.Contains(goal)) return null;
            return box;
        }

        public NavPath PathTo(Vec2 goal, bool avoidEnemy = true)
        {
            Charge(_m.Config.NavPlanCost);
            return Plan(goal, avoidEnemy, null);
        }

        public float HeadingTo(Vec2 goal, bool avoidEnemy = true)
        {
            Charge(_m.Config.NavPlanCost);
            NavPath p = Plan(goal, avoidEnemy, null);
            return p.Found ? p.HeadingFrom(_r.Position) : ArenaMath.AngleTo(_r.Position, goal);
        }

        private NavPath Plan(Vec2 goal, bool avoidEnemy, Func<Vec2, Vec2, float> cost)
        {
            Vec2 here = _r.Position;
            Vec2 start = _g.NearestFree(here, null);
            Vec2 end = _g.NearestFree(goal, null);
            ArenaRect? enemy = EnemyBox(avoidEnemy, start, end);
            if (enemy.HasValue && !_g.IsFree(end, enemy)) enemy = null;
            NavGraph.Search s = _g.From(start, enemy, cost);
            if (_g.CostTo(s, end, out int via, cost) < 0f && enemy.HasValue)
            {
                // Boxed in by the enemy: plan as if it weren't there.
                s = _g.From(start, null, cost);
                _g.CostTo(s, end, out via, cost);
            }
            if (via < 0 && !_g.IsFree(goal, null))
            {
                // A goal inside cover whose nearest free spot is sealed off (a pocket shot hollow inside a big block):
                // go to the reachable waypoint closest to the goal instead.
                int near = -1; float nearD = float.MaxValue;
                for (int i = 0; i < s.Nodes.Count; i++)
                {
                    if (s.Dist[i] == float.MaxValue) continue;
                    float d = Vec2.Distance(s.Nodes[i], goal);
                    if (d < nearD) { nearD = d; near = i; }
                }
                if (near == 0) return new NavPath(new[] { here }, true); // already as close as it gets
                if (near > 0) { end = s.Nodes[near]; via = s.Prev[near]; }
            }
            if (via < 0) return new NavPath(new[] { here }, false);
            List<Vec2> pts = _g.Route(s, via, end);
            if (Vec2.Distance(here, start) > 0.5f) pts.Insert(0, here);
            if (avoidEnemy) AddWander(pts, enemy); // a ram goes straight in
            return new NavPath(pts, true);
        }

        /// <summary>
        /// Bends long straight legs sideways by this robot's wander (scaled by the leg's length), so open
        /// ground isn't crossed on the same line every match. Skipped where the bend would touch cover.
        /// </summary>
        private void AddWander(List<Vec2> pts, ArenaRect? enemy)
        {
            if (MathF.Abs(_g.Wander) < 0.5f) return;
            for (int i = pts.Count - 2; i >= 0; i--)
            {
                Vec2 a = pts[i], b = pts[i + 1], d = b - a;
                float len = d.Length;
                if (len < 300f) continue;
                Vec2 side = new Vec2(-d.Y, d.X) / len;
                Vec2 mid = a + d * 0.5f + side * (_g.Wander * MathF.Min(1f, len / 800f));
                if (_g.IsFree(mid, enemy) && _g.Visible(a, mid, enemy) && _g.Visible(mid, b, enemy)) pts.Insert(i + 1, mid);
            }
        }

        public bool FindCover(Vec2 threat, out Vec2 spot, float maxTravel = 900f)
        {
            Charge(_m.Config.NavQueryCost);
            Vec2 start = _g.NearestFree(_r.Position, null);
            spot = _r.Position;
            if (!_g.ShotClear(threat, _r.Position) && _g.IsFree(_r.Position, null)) return true; // already hidden
            NavGraph.Search s = _g.From(start, null);
            float best = float.MaxValue;
            foreach (Vec2 p in _g.PerimeterSamples())
            {
                if (!_g.IsFree(p, null) || _g.ShotClear(threat, p)) continue;
                float c = _g.CostTo(s, p, out _);
                if (c < 0f || c > maxTravel || c >= best) continue;
                best = c; spot = p;
            }
            return best < float.MaxValue;
        }

        public bool FindFiringSpot(Vec2 target, float preferredRange, out Vec2 spot, float maxTravel = 900f)
        {
            Charge(_m.Config.NavQueryCost);
            Vec2 here = _r.Position;
            float range = preferredRange > 0f ? preferredRange : ArenaMath.Clamp(Vec2.Distance(here, target), 200f, 600f);
            spot = here;
            float RangeError(Vec2 p) => preferredRange > 0f ? MathF.Abs(Vec2.Distance(p, target) - range) : 0f;

            NavGraph.Search s = _g.From(_g.NearestFree(here, null), null);
            float best = float.MaxValue;
            if (_g.IsFree(here, null) && _g.ShotClear(here, target)) best = 1.5f * RangeError(here);
            foreach (float k in new[] { 1f, 0.8f, 1.2f, 0.6f })
            {
                float rad = range * k;
                for (int i = 0; i < 24; i++)
                {
                    Vec2 p = target + Vec2.FromAngle(i * 15f, rad);
                    if (!_g.IsFree(p, null) || !_g.ShotClear(p, target)) continue;
                    float c = _g.CostTo(s, p, out _);
                    if (c < 0f || c > maxTravel) continue;
                    float score = c + 1.5f * RangeError(p);
                    if (score < best) { best = score; spot = p; }
                }
            }
            return best < float.MaxValue;
        }

        public NavPath FlankRoute(Vec2 enemyPosition, float enemyHeading, float range = 260f)
        {
            Charge(_m.Config.NavQueryCost);
            // Edges the enemy can see cost extra, so the route prefers to approach behind cover.
            float Exposed(Vec2 a, Vec2 b)
            {
                float len = Vec2.Distance(a, b), seen = 0f;
                for (int k = 1; k <= 4; k++) if (_g.ShotClear(enemyPosition, a + (b - a) * (k / 5f))) seen += 0.25f;
                return len * (1f + 3f * seen);
            }

            NavPath best = new NavPath(new[] { _r.Position }, false);
            float bestCost = float.MaxValue;
            void Try(float side, float dist)
            {
                Vec2 goal = _g.NearestFree(enemyPosition + Vec2.FromAngle(enemyHeading + side, dist), null);
                if (!_g.ShotClear(goal, enemyPosition)) return; // must be able to shoot from the end
                // A spot pushed back in front of the enemy (by a wall or cover) is no flank.
                if (MathF.Abs(ArenaMath.AngleDelta(enemyHeading, ArenaMath.AngleTo(enemyPosition, goal))) <= 60f) return;
                NavPath p = Plan(goal, true, Exposed);
                if (!p.Found) return;
                float cost = 0f;
                for (int i = 1; i < p.Points.Count; i++) cost += Exposed(p.Points[i - 1], p.Points[i]);
                if (cost < bestCost) { bestCost = cost; best = p; }
            }
            foreach (float side in new[] { 90f, -90f, 180f, 135f, -135f }) Try(side, range);
            if (best.Found) return best;
            // Dense cover can block all five: widen the search to other distances and angles (still off the nose).
            foreach (float dist in new[] { range * 0.65f, range * 1.4f, range * 1.8f })
                foreach (float side in new[] { 90f, -90f, 180f, 135f, -135f, 70f, -70f, 110f, -110f, 160f, -160f })
                    Try(side, dist);
            return best;
        }

        public bool IsFree(Vec2 point)
        {
            Charge(_m.Config.NavCheckCost);
            return _g.IsFree(point, null);
        }

        public bool ClearShot(Vec2 from, Vec2 to)
        {
            Charge(_m.Config.NavCheckCost);
            return _g.ShotClear(from, to);
        }
    }
}
