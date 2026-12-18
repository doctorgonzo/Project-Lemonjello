using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>
    /// One SALVO round: a seeded landscape, 2-6 cannons, and simultaneous volleys until one cannon or team is left.
    /// Deterministic and engine-free: the same seed, setups and orders always give the same round.
    ///
    /// Drive it with <see cref="BeginVolley"/> then <see cref="Step"/> until <see cref="VolleyDone"/> (one tick per call,
    /// for a viewer), or <see cref="FireVolley"/> to run a whole volley at once.
    /// </summary>
    public sealed class SalvoMatch
    {
        private readonly SalvoConfig _cfg;
        private readonly SalvoRandom _rng;
        private readonly SalvoTerrain _terrain;
        private readonly SalvoCannon[] _cannons;
        private readonly List<SalvoShell> _shells = new List<SalvoShell>();
        private readonly List<SalvoEvent> _events = new List<SalvoEvent>();
        private int _nextShellId;
        private int _volleyTicks;
        private readonly HashSet<int> _freshShells = new HashSet<int>();

        public SalvoConfig Config => _cfg;
        public SalvoTerrain Terrain => _terrain;
        public IReadOnlyList<SalvoCannon> Cannons => _cannons;
        public IReadOnlyList<SalvoShell> Shells => _shells;
        public IReadOnlyList<SalvoEvent> Events => _events;
        /// <summary>This volley's wind (positive blows right). Rolled when the previous volley ends.</summary>
        public float Wind { get; private set; }
        /// <summary>The current (or next) volley number, from 1.</summary>
        public int Turn { get; private set; } = 1;
        /// <summary>Ticks since the round began.</summary>
        public int Tick { get; private set; }
        /// <summary>True when no volley is in flight (before the first, between volleys, and after the round).</summary>
        public bool VolleyDone { get; private set; } = true;
        public bool RoundOver => Result != null;
        public SalvoResult Result { get; private set; }

        /// <param name="setups">One per cannon, 2-6. Teams: all -1 (free-for-all) or all set.</param>
        /// <param name="heights">Optional fixed landscape (one height per column; its length sets the map width). Null = generate from the seed.</param>
        /// <param name="cannonX">Optional fixed cannon positions. Null = seeded spots with minimum spacing.</param>
        public SalvoMatch(SalvoConfig cfg, int seed, IList<SalvoCannonSetup> setups, float[] heights = null, float[] cannonX = null)
        {
            _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            if (setups == null || setups.Count < cfg.MinCannons || setups.Count > cfg.MaxCannons)
                throw new ArgumentException($"SALVO needs {cfg.MinCannons}-{cfg.MaxCannons} cannons.");
            bool anyTeam = false, anyFree = false;
            foreach (SalvoCannonSetup s in setups) { if (s.Team < 0) anyFree = true; else anyTeam = true; }
            if (anyTeam && anyFree) throw new ArgumentException("Give every cannon a team, or none (free-for-all).");
            if (cannonX != null && cannonX.Length != setups.Count) throw new ArgumentException("One position per cannon.");

            _rng = new SalvoRandom(seed);
            bool generated = heights == null;
            _terrain = new SalvoTerrain(heights ?? SalvoTerrain.Generate(cfg, _rng));
            float[] xs = cannonX ?? PlaceCannons(setups.Count);
            if (generated) foreach (float x in xs) _terrain.Flatten(x, cfg.PadHalfWidth);

            _cannons = new SalvoCannon[setups.Count];
            for (int i = 0; i < setups.Count; i++)
            {
                SalvoCannonSetup s = setups[i];
                var c = new SalvoCannon
                {
                    Index = i, Name = string.IsNullOrEmpty(s.Name) ? $"Cannon {i + 1}" : s.Name, Team = s.Team < 0 ? i : s.Team,
                    X = xs[i], Health = cfg.CannonHealth, MaxHealth = cfg.CannonHealth, Shield = MathF.Max(0f, s.Shield),
                    Parachutes = Math.Max(0, s.Parachutes), Radius = cfg.CannonRadius,
                };
                c.Y = _terrain.HeightAt(c.X);
                if (s.Items != null) for (int k = 1; k < SalvoItems.Count && k < s.Items.Length; k++) c.Items[k] = Math.Max(0, s.Items[k]);
                _cannons[i] = c;
            }
            Wind = RollWind();
        }

        // ------------------------------------------------------------ set-up

        private float RollWind() => _cfg.WindMin == _cfg.WindMax ? _cfg.WindMin : _rng.Range(_cfg.WindMin, _cfg.WindMax);

        private float[] PlaceCannons(int n)
        {
            float lo = _cfg.EdgeMargin, hi = _terrain.Width - _cfg.EdgeMargin;
            var xs = new List<float>(n);
            for (int layout = 0; layout < 300; layout++)
            {
                bool slopeRule = layout < 200;
                xs.Clear();
                for (int pick = 0; pick < 300 && xs.Count < n; pick++)
                {
                    float x = _rng.Range(lo, hi);
                    bool ok = true;
                    foreach (float o in xs) if (MathF.Abs(o - x) < _cfg.MinCannonSpacing) { ok = false; break; }
                    if (ok && slopeRule)
                    {
                        float p = _cfg.PadHalfWidth;
                        float slope = MathF.Abs(_terrain.HeightAt(x + p) - _terrain.HeightAt(x - p)) / (2f * p);
                        ok = slope <= _cfg.MaxStartSlope;
                    }
                    if (ok) xs.Add(x);
                }
                if (xs.Count == n) return xs.ToArray();
            }
            // Fallback (only if the spacing can't fit by chance): evenly spaced, in a seeded order.
            var even = new float[n];
            for (int i = 0; i < n; i++) even[i] = lo + (hi - lo) * (i + 0.5f) / n;
            for (int i = n - 1; i > 0; i--) { int j = (int)(_rng.NextFloat() * (i + 1)); (even[i], even[j]) = (even[j], even[i]); }
            return even;
        }

        // ------------------------------------------------------------ volleys

        /// <summary>
        /// Starts a volley. orders[i] is cannon i's order (missing or <see cref="SalvoOrder.Skip"/> = skip; ignored for
        /// cannons that are out). Actions (repair, digout, wall) happen first, in cannon order; then every shell launches
        /// together.
        /// </summary>
        public void BeginVolley(IList<SalvoOrder> orders)
        {
            if (RoundOver) throw new InvalidOperationException("The round is over.");
            if (!VolleyDone) throw new InvalidOperationException("A volley is already in flight.");
            VolleyDone = false;
            _volleyTicks = 0;
            Emit(SalvoEventType.VolleyBegan, value: Wind);

            var shots = new List<(SalvoCannon c, SalvoOrder o)>();
            for (int i = 0; i < _cannons.Length; i++)
            {
                SalvoCannon c = _cannons[i];
                if (!c.Alive) continue;
                SalvoOrder o = orders != null && i < orders.Count ? orders[i] : SalvoOrder.Skip;
                if (!o.Fire) { Emit(SalvoEventType.Skipped, cannon: i); continue; }
                o.Angle = ArenaMath.Clamp(o.Angle, 0f, 180f);
                o.Power = ArenaMath.Clamp(o.Power, 0f, 100f);
                if (!SalvoItems.IsOrderable(o.Item) || c.Count(o.Item) <= 0)
                {
                    Emit(SalvoEventType.OrderRejected, cannon: i, item: o.Item);
                    continue;
                }
                if (o.Item != SalvoItem.Basic) c.Items[(int)o.Item]--;
                c.LastOrder = o;
                switch (o.Item)
                {
                    case SalvoItem.RepairKit:
                    {
                        float heal = MathF.Min(_cfg.RepairAmount, c.MaxHealth - c.Health);
                        c.Health += heal;
                        Emit(SalvoEventType.Repaired, cannon: i, item: o.Item, value: heal);
                        break;
                    }
                    case SalvoItem.Digout:
                    {
                        bool cleared = _terrain.LowerTo(c.X, _cfg.DigoutRadius, c.Y);
                        Emit(SalvoEventType.Digout, cannon: i, item: o.Item, value: cleared ? 1f : 0f);
                        UpdateBuried(i);
                        break;
                    }
                    case SalvoItem.DirtWall:
                    {
                        float x0 = o.Angle <= 90f ? c.X + _cfg.WallGap : c.X - _cfg.WallGap - _cfg.WallWidth;
                        float top = MathF.Min(_cfg.MapHeight, c.Y + _cfg.WallHeight);
                        _terrain.RaiseTo(x0, x0 + _cfg.WallWidth, top);
                        Emit(SalvoEventType.Wall, cannon: i, item: o.Item, value: top, pos: new Vec2(x0 + _cfg.WallWidth * 0.5f, c.Y));
                        UpdateBuried(i);
                        break;
                    }
                    default:
                        shots.Add((c, o));
                        break;
                }
            }

            foreach ((SalvoCannon c, SalvoOrder o) in shots)
            {
                if (c.Buried)
                {
                    // The shot is lost, but it digs (designer 2026-12-18): a buried cannon can always shoot its way out.
                    float depth = _cfg.SmotherDepth(o.Item);
                    bool dug = _terrain.LowerBy(c.X, _cfg.DigoutRadius, depth, c.Y);
                    Emit(SalvoEventType.Smothered, cannon: c.Index, item: o.Item, value: dug ? depth : 0f, pos: c.Centre);
                    if (dug) UpdateBuried(c.Index);
                    continue;
                }
                Vec2 dir = Vec2.FromAngle(o.Angle);
                var sh = new SalvoShell
                {
                    Id = _nextShellId, Origin = _nextShellId++, Owner = c.Index, Item = o.Item,
                    Position = c.Centre + dir * _cfg.BarrelLength, Velocity = dir * (o.Power / 100f * _cfg.MaxShellSpeed),
                };
                _shells.Add(sh);
                _freshShells.Add(sh.Id);
                Emit(SalvoEventType.Launched, cannon: c.Index, item: o.Item, shell: sh.Id, value: o.Angle, value2: o.Power, pos: sh.Position);
            }
            if (_shells.Count == 0) EndVolley();
        }

        /// <summary>Advances the volley in flight by one tick. Does nothing when <see cref="VolleyDone"/>.</summary>
        public void Step()
        {
            if (VolleyDone) return;
            Tick++;
            _volleyTicks++;
            float dt = _cfg.TickSeconds;
            Vec2 acc = new Vec2(Wind * _cfg.WindAccelPerUnit, -_cfg.Gravity);

            int count = _shells.Count;
            var dead = new bool[count];
            List<SalvoShell> born = null;
            for (int s = 0; s < count; s++)
            {
                SalvoShell sh = _shells[s];
                bool fresh = _freshShells.Remove(sh.Id);
                Vec2 p0 = sh.Position, v0 = sh.Velocity;
                Vec2 p1 = p0 + v0 * dt + acc * (0.5f * dt * dt);
                Vec2 v1 = v0 + acc * dt;
                HitKind hit = Trace(p0, p1, fresh, true, out Vec2 at, out int direct);
                if (hit == HitKind.OffMap)
                {
                    dead[s] = true;
                    Emit(SalvoEventType.OffMap, cannon: sh.Owner, item: sh.Item, shell: sh.Id, origin: sh.Origin, pos: at);
                    continue;
                }
                if (hit != HitKind.None)
                {
                    dead[s] = true;
                    Detonate(sh.Owner, sh.Item, sh.Id, at, direct, sh.Origin);
                    continue;
                }
                sh.Position = p1;
                sh.Velocity = v1;
                if (sh.Item == SalvoItem.Cluster && !sh.IsBomblet && v0.Y > 0f && v1.Y <= 0f)
                {
                    dead[s] = true;
                    born ??= new List<SalvoShell>();
                    int n = Math.Max(1, _cfg.ClusterBomblets);
                    for (int k = 0; k < n; k++)
                    {
                        float off = (k - (n - 1) * 0.5f) * _cfg.ClusterSpread;
                        born.Add(new SalvoShell
                        {
                            Id = _nextShellId++, Origin = sh.Origin, Owner = sh.Owner, Item = SalvoItem.Cluster, IsBomblet = true,
                            Position = p1, Velocity = new Vec2(v1.X + off, v1.Y),
                        });
                    }
                    Emit(SalvoEventType.Split, cannon: sh.Owner, item: sh.Item, shell: sh.Id, value: n, pos: p1);
                }
            }
            for (int s = count - 1; s >= 0; s--) if (dead[s]) _shells.RemoveAt(s);
            if (born != null) _shells.AddRange(born);

            if (_shells.Count > 0 && _volleyTicks >= _cfg.MaxVolleySeconds * _cfg.TickRate)
            {
                foreach (SalvoShell sh in _shells)
                    Emit(SalvoEventType.OffMap, cannon: sh.Owner, item: sh.Item, shell: sh.Id, origin: sh.Origin, pos: sh.Position, text: "timeout");
                _shells.Clear();
            }
            if (_shells.Count == 0) EndVolley();
        }

        /// <summary>Begins a volley and runs it to the end.</summary>
        public void FireVolley(IList<SalvoOrder> orders)
        {
            BeginVolley(orders);
            while (!VolleyDone) Step();
        }

        private void EndVolley()
        {
            VolleyDone = true;
            _freshShells.Clear();
            var aliveTeams = new List<int>();
            foreach (SalvoCannon c in _cannons) if (c.Alive && !aliveTeams.Contains(c.Team)) aliveTeams.Add(c.Team);

            SalvoResult res = null;
            if (aliveTeams.Count == 0) res = new SalvoResult { Draw = true, Reason = "all out" };
            else if (aliveTeams.Count == 1) res = new SalvoResult { WinnerTeam = aliveTeams[0], Reason = "last standing" };
            else if (Turn >= _cfg.TurnLimit)
            {
                int best = -1; float bestHp = -1f; bool tie = false;
                foreach (int team in aliveTeams)
                {
                    float hp = 0f;
                    foreach (SalvoCannon c in _cannons) if (c.Alive && c.Team == team) hp += c.Health;
                    if (hp > bestHp) { bestHp = hp; best = team; tie = false; }
                    else if (hp == bestHp) tie = true;
                }
                res = tie ? new SalvoResult { Draw = true, Reason = "turn limit" } : new SalvoResult { WinnerTeam = best, Reason = "turn limit" };
            }

            if (res == null)
            {
                Turn++;
                Wind = RollWind();
                Emit(SalvoEventType.VolleyEnded, value: Wind);
                return;
            }
            Emit(SalvoEventType.VolleyEnded);
            var survivors = new List<int>();
            foreach (SalvoCannon c in _cannons) if (c.Alive) survivors.Add(c.Index);
            res.Survivors = survivors.ToArray();
            res.Turns = Turn;
            Result = res;
            Emit(SalvoEventType.RoundOver, text: res.ToString());
        }

        // ------------------------------------------------------------ flight

        private enum HitKind { None, Ground, Cannon, OffMap }

        /// <summary>Walks the segment in steps of at most one unit and reports the first thing it meets.</summary>
        private HitKind Trace(Vec2 p0, Vec2 p1, bool checkStart, bool checkCannons, out Vec2 at, out int cannon)
        {
            cannon = -1;
            Vec2 d = p1 - p0;
            int n = Math.Max(1, (int)MathF.Ceiling(d.Length));
            for (int k = checkStart ? 0 : 1; k <= n; k++)
            {
                Vec2 q = p0 + d * ((float)k / n);
                at = q;
                if (q.X < 0f || q.X >= _terrain.Width) return HitKind.OffMap;
                if (checkCannons)
                {
                    float r2 = _cfg.CannonRadius * _cfg.CannonRadius;
                    foreach (SalvoCannon c in _cannons)
                        if (c.Alive && (q - c.Centre).LengthSquared <= r2) { cannon = c.Index; return HitKind.Cannon; }
                }
                if (q.Y <= _terrain.HeightAt(q.X)) return HitKind.Ground;
            }
            at = p1;
            return HitKind.None;
        }

        /// <summary>
        /// Where a basic shell from this cannon would come down with the current wind and terrain, ignoring other
        /// cannons; false if it would leave the map. For checks (and maybe later aim previews; not exposed to bots).
        /// </summary>
        internal bool PreviewLanding(int cannon, float angle, float power, out Vec2 landing)
        {
            SalvoCannon c = _cannons[cannon];
            float dt = _cfg.TickSeconds;
            Vec2 acc = new Vec2(Wind * _cfg.WindAccelPerUnit, -_cfg.Gravity);
            Vec2 dir = Vec2.FromAngle(ArenaMath.Clamp(angle, 0f, 180f));
            Vec2 p = c.Centre + dir * _cfg.BarrelLength, v = dir * (ArenaMath.Clamp(power, 0f, 100f) / 100f * _cfg.MaxShellSpeed);
            for (int t = 0; t < _cfg.MaxVolleySeconds * _cfg.TickRate; t++)
            {
                Vec2 p1 = p + v * dt + acc * (0.5f * dt * dt);
                HitKind hit = Trace(p, p1, t == 0, false, out landing, out _);
                if (hit == HitKind.OffMap) return false;
                if (hit != HitKind.None) return true;
                v += acc * dt;
                p = p1;
            }
            landing = p;
            return false;
        }

        // ------------------------------------------------------------ blasts, damage, dirt

        /// <summary>Sets off a shell's effect at a point. Internal so checks can place blasts exactly.</summary>
        internal void Detonate(int source, SalvoItem item, int shellId, Vec2 at, int direct, int origin = -1)
        {
            float r = _cfg.BlastRadius(item), dmg = _cfg.BlastDamage(item);
            Emit(SalvoEventType.Blast, cannon: direct, source: source, item: item, shell: shellId, origin: origin, value: r, value2: dmg, pos: at);
            if (item == SalvoItem.DirtBall)
            {
                if (_terrain.AddMound(at.X, at.Y, r, _cfg.MapHeight))
                    Emit(SalvoEventType.Mound, source: source, item: item, shell: shellId, value: r, pos: at);
                UpdateBuried(source);
                return;
            }
            if (dmg > 0f)
                foreach (SalvoCannon c in _cannons)
                {
                    if (!c.Alive) continue;
                    float d = MathF.Max(0f, Vec2.Distance(at, c.Centre) - c.Radius);
                    if (d < r) ApplyDamage(c, dmg * (1f - d / r), source, "blast", item);
                }
            if (_terrain.DigCrater(at.X, at.Y, r))
            {
                Emit(SalvoEventType.Crater, source: source, item: item, shell: shellId, value: r, pos: at);
                Settle(source);
                UpdateBuried(source);
            }
        }

        private void ApplyDamage(SalvoCannon c, float amount, int source, string cause, SalvoItem item)
        {
            if (!c.Alive || amount <= 0f) return;
            float absorbed = MathF.Min(c.Shield, amount);
            float hadShield = c.Shield;
            c.Shield -= absorbed;
            float hp = MathF.Min(c.Health, amount - absorbed);
            c.Health -= hp;
            Emit(SalvoEventType.Damage, cannon: c.Index, source: source, item: item, value: hp, value2: absorbed, text: cause);
            if (hadShield > 0f && c.Shield <= 0f) { c.Shield = 0f; Emit(SalvoEventType.ShieldBroken, cannon: c.Index, source: source, item: item); }
            bool enemy = source >= 0 && _cannons[source].Team != c.Team;
            if (enemy) _cannons[source].DamageDealt += hp + absorbed;
            if (c.Health <= 0f)
            {
                c.Health = 0f;
                c.Alive = false;
                if (enemy) _cannons[source].Kills++;
                Emit(SalvoEventType.CannonOut, cannon: c.Index, source: source, item: item);
            }
        }

        /// <summary>Drops every cannon whose ground was dug away; the living take fall damage unless a parachute saves them.</summary>
        private void Settle(int source)
        {
            foreach (SalvoCannon c in _cannons)
            {
                float g = _terrain.HeightAt(c.X);
                if (g >= c.Y) continue;
                float drop = c.Y - g;
                c.Y = g;
                if (!c.Alive || drop < _cfg.FallIgnoreBelow) continue;
                if (c.Parachutes > 0)
                {
                    c.Parachutes--;
                    Emit(SalvoEventType.Fell, cannon: c.Index, source: source, value: drop, value2: 1f);
                    continue;
                }
                Emit(SalvoEventType.Fell, cannon: c.Index, source: source, value: drop);
                ApplyDamage(c, MathF.Min(_cfg.FallDamageMax, drop * _cfg.FallDamagePerUnit), source, "fall", SalvoItem.Basic);
            }
        }

        private void UpdateBuried(int source)
        {
            foreach (SalvoCannon c in _cannons)
            {
                if (!c.Alive) continue;
                bool buried = _terrain.HeightAt(c.X) - c.Y >= _cfg.BuryDepth;
                if (buried == c.Buried) continue;
                c.Buried = buried;
                Emit(buried ? SalvoEventType.Buried : SalvoEventType.DugOut, cannon: c.Index, source: buried ? source : -1);
            }
        }

        // ------------------------------------------------------------ events and hashing

        private void Emit(SalvoEventType type, int cannon = -1, int source = -1, SalvoItem item = SalvoItem.Basic, int shell = -1, int origin = -1,
            float value = 0f, float value2 = 0f, Vec2 pos = default, string text = null)
        {
            _events.Add(new SalvoEvent
            {
                Tick = Tick, Turn = Turn, Type = type, Cannon = cannon, Source = source, Item = item, Shell = shell, Origin = origin >= 0 ? origin : shell,
                Value = value, Value2 = value2, Position = pos, Text = text,
            });
        }

        /// <summary>A fingerprint of the whole round state: terrain, cannons, shells, wind, turn and the random generator.</summary>
        public ulong StateHash()
        {
            ulong h = 1469598103934665603UL;
            void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
            void MixF(float f) => Mix((uint)BitConverter.SingleToInt32Bits(f));
            for (int i = 0; i < _terrain.Width; i++) MixF(_terrain[i]);
            foreach (SalvoCannon c in _cannons)
            {
                MixF(c.X); MixF(c.Y); MixF(c.Health); MixF(c.Shield); Mix((ulong)c.Parachutes); Mix((ulong)c.Team);
                Mix(c.Buried ? 1UL : 0UL); Mix(c.Alive ? 1UL : 0UL); MixF(c.DamageDealt); Mix((ulong)c.Kills);
                foreach (int n in c.Items) Mix((ulong)n);
            }
            foreach (SalvoShell s in _shells) { Mix((ulong)s.Id); Mix((ulong)s.Item); MixF(s.Position.X); MixF(s.Position.Y); MixF(s.Velocity.X); MixF(s.Velocity.Y); }
            MixF(Wind); Mix((ulong)Turn); Mix((ulong)Tick); Mix(_rng.State); Mix((ulong)_events.Count); Mix(VolleyDone ? 1UL : 0UL);
            return h;
        }
    }
}
