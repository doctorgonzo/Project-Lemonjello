using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Coachbots.Api;
using Coachbots.Salvo;

namespace Coachbots.Dev
{
    /// <summary>SALVO step 1 (designer 2026-12-17): the deterministic simulation core.</summary>
    public static class SalvoChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== SALVO simulation");
            TerrainChecks(check);
            BallisticChecks(check);
            CraterChecks(check);
            FallChecks(check);
            DamageChecks(check);
            ClusterChecks(check);
            DirtChecks(check);
            RepairChecks(check);
            RoundChecks(check);
            DeterminismAndSpeed(check);
        }

        // ------------------------------------------------------------ helpers

        private static SalvoCannonSetup[] Ffa(int n) => Enumerable.Range(0, n).Select(i => new SalvoCannonSetup { Name = "C" + i }).ToArray();

        private static float[] Flat(float h, int width = 2400) => Enumerable.Repeat(h, width).ToArray();

        private static SalvoConfig Calm() => new SalvoConfig { WindMin = 0f, WindMax = 0f };

        private static SalvoMatch FlatMatch(SalvoConfig cfg, float ground, params float[] xs) => FlatMatch(cfg, ground, Ffa(xs.Length), xs);

        private static SalvoMatch FlatMatch(SalvoConfig cfg, float ground, SalvoCannonSetup[] setups, float[] xs) =>
            new SalvoMatch(cfg, 1, setups, Flat(ground, cfg.MapWidth), xs);

        private static SalvoOrder[] Orders(int n, int who, SalvoOrder o)
        {
            var a = new SalvoOrder[n];
            a[who] = o;
            return a;
        }

        private static IEnumerable<SalvoEvent> Of(SalvoMatch m, SalvoEventType t) => m.Events.Where(e => e.Type == t);

        private static bool Near(float a, float b, float tol) => MathF.Abs(a - b) <= tol;

        /// <summary>Closed-form landing x of a shot over flat ground with constant wind acceleration.</summary>
        private static float ClosedFormX(SalvoConfig cfg, Vec2 centre, float angle, float power, float ground, float wind)
        {
            Vec2 dir = Vec2.FromAngle(angle);
            Vec2 p0 = centre + dir * cfg.BarrelLength;
            Vec2 v = dir * (power / 100f * cfg.MaxShellSpeed);
            double g = cfg.Gravity, ax = wind * cfg.WindAccelPerUnit;
            double t = (v.Y + Math.Sqrt((double)v.Y * v.Y + 2 * g * (p0.Y - ground))) / g;
            return (float)(p0.X + v.X * t + 0.5 * ax * t * t);
        }

        // ------------------------------------------------------------ terrain and placement

        private static void TerrainChecks(Action<string, bool> check)
        {
            var cfg = new SalvoConfig();
            var a = new SalvoMatch(cfg, 7, Ffa(4));
            var b = new SalvoMatch(cfg, 7, Ffa(4));
            var c = new SalvoMatch(cfg, 8, Ffa(4));
            check("same seed gives the same terrain and cannon spots",
                a.Terrain.ToArray().SequenceEqual(b.Terrain.ToArray()) && a.Cannons.Select(k => k.X).SequenceEqual(b.Cannons.Select(k => k.X)));
            check("a different seed gives different terrain", !a.Terrain.ToArray().SequenceEqual(c.Terrain.ToArray()));

            bool spacing = true, margins = true, range = true, pads = true, resting = true, hilly = true;
            for (int seed = 1; seed <= 60; seed++)
            {
                var m = new SalvoMatch(cfg, seed, Ffa(6));
                float[] h = m.Terrain.ToArray();
                if (h.Length != cfg.MapWidth || h.Any(y => y < cfg.TerrainMin || y > cfg.TerrainMax)) range = false;
                if (h.Max() - h.Min() < 100f) hilly = false;
                var xs = m.Cannons.Select(k => k.X).OrderBy(x => x).ToArray();
                for (int i = 1; i < xs.Length; i++) if (xs[i] - xs[i - 1] < cfg.MinCannonSpacing) spacing = false;
                if (xs[0] < cfg.EdgeMargin || xs[xs.Length - 1] > cfg.MapWidth - cfg.EdgeMargin) margins = false;
                foreach (SalvoCannon k in m.Cannons)
                {
                    if (m.Terrain.HeightAt(k.X - 12) != m.Terrain.HeightAt(k.X + 12)) pads = false;
                    if (k.Y != m.Terrain.HeightAt(k.X) || k.Buried) resting = false;
                }
            }
            check("6 cannons are always at least 300 apart (60 seeds)", spacing);
            check("cannons keep clear of the map sides", margins);
            check("terrain stays within its height range", range);
            check("terrain is hilly (over 100 units of relief on every seed)", hilly);
            check("each cannon stands on a level pad", pads);
            check("cannons start resting on the ground, not buried", resting);
        }

        // ------------------------------------------------------------ flight

        private static void BallisticChecks(Action<string, bool> check)
        {
            var cfg = Calm();
            bool allNear = true;
            string worst = "";
            float worstErr = 0f;
            foreach ((float ang, float pow) in new[] { (45f, 70f), (60f, 50f), (30f, 80f), (75f, 60f), (20f, 40f) })
            {
                SalvoMatch m = FlatMatch(cfg, 200f, 300f, 2300f);
                m.FireVolley(Orders(2, 0, SalvoOrder.Shot(ang, pow)));
                SalvoEvent blast = Of(m, SalvoEventType.Blast).Single();
                float expect = ClosedFormX(cfg, new Vec2(300f, 210f), ang, pow, 200f, 0f);
                float err = MathF.Abs(blast.Position.X - expect);
                if (err > worstErr) { worstErr = err; worst = $"{ang}deg {pow}%: {blast.Position.X:0.0} vs {expect:0.0}"; }
                if (err > 3f) allNear = false;
            }
            check($"no-wind landing matches the closed-form formula within 3 units (worst {worst})", allNear);

            float Land(float wind)
            {
                var c = new SalvoConfig { WindMin = wind, WindMax = wind };
                SalvoMatch m = FlatMatch(c, 200f, 300f, 2300f);
                m.FireVolley(Orders(2, 0, SalvoOrder.Shot(50f, 60f)));
                return Of(m, SalvoEventType.Blast).Single().Position.X;
            }
            float calm = Land(0f), tail = Land(5f), head = Land(-5f);
            float expectTail = ClosedFormX(new SalvoConfig(), new Vec2(300f, 210f), 50f, 60f, 200f, 5f);
            check($"tailwind carries the shell further ({tail:0} > {calm:0}), headwind shorter ({head:0})", tail > calm + 50f && head < calm - 50f);
            check($"wind drift matches the formula ({tail:0.0} vs {expectTail:0.0})", Near(tail, expectTail, 3f));

            var w = new SalvoMatch(new SalvoConfig(), 3, Ffa(2));
            var winds = new List<float>();
            for (int i = 0; i < 30; i++) { winds.Add(w.Wind); w.FireVolley(new SalvoOrder[2]); }
            check("wind is new each volley and stays within -10..10", winds.Distinct().Count() > 25 && winds.All(x => x >= -10f && x <= 10f));

            SalvoMatch off = FlatMatch(cfg, 200f, 150f, 2000f);
            off.FireVolley(Orders(2, 0, SalvoOrder.Shot(170f, 100f)));
            check("a shell leaving the side of the map ends with no blast",
                Of(off, SalvoEventType.OffMap).Count() == 1 && !Of(off, SalvoEventType.Blast).Any() && off.Shells.Count == 0);

            SalvoMatch up = FlatMatch(cfg, 200f, 1000f, 2000f);
            up.FireVolley(Orders(2, 0, SalvoOrder.Shot(90f, 40f)));
            SalvoEvent self = Of(up, SalvoEventType.Blast).Single();
            check("a shell fired straight up comes back down on its own cannon", self.Cannon == 0 && up.Cannons[0].Health < 100f);

            SalvoMatch sk = FlatMatch(cfg, 200f, 500f, 1200f, 1900f);
            ulong before = sk.Terrain.ToArray().Aggregate(0UL, (h, y) => h * 31 + (ulong)BitConverter.SingleToInt32Bits(y));
            sk.FireVolley(new SalvoOrder[3]);
            ulong after = sk.Terrain.ToArray().Aggregate(0UL, (h, y) => h * 31 + (ulong)BitConverter.SingleToInt32Bits(y));
            check("skipping fires nothing (3 skips, no launches, terrain unchanged, next turn)",
                Of(sk, SalvoEventType.Skipped).Count() == 3 && !Of(sk, SalvoEventType.Launched).Any() && before == after && sk.Turn == 2 && sk.VolleyDone);
        }

        // ------------------------------------------------------------ craters

        private static void CraterChecks(Action<string, bool> check)
        {
            var t = new SalvoTerrain(Flat(300f));
            float[] before = t.ToArray();
            t.DigCrater(1200f, 300f, 40f);
            float[] after = t.ToArray();
            bool outside = true, insideDug = false, neverRaised = true;
            for (int i = 0; i < before.Length; i++)
            {
                if (after[i] > before[i]) neverRaised = false;
                bool inside = MathF.Abs(i + 0.5f - 1200f) < 40f;
                if (!inside && after[i] != before[i]) outside = false;
                if (inside && after[i] < before[i]) insideDug = true;
            }
            check("a crater changes only the columns inside its radius", outside && insideDug && neverRaised);
            check("crater depth at the centre is the radius (dirt above falls in)", Near(after[1200], 260f, 0.1f));

            var deep = new SalvoTerrain(Flat(300f));
            deep.DigCrater(1200f, 200f, 40f);
            check("a crater wholly underground lowers the surface by its full width (dirt falls in)", Near(deep[1200], 220f, 0.1f));

            SalvoMatch m = FlatMatch(Calm(), 200f, 400f, 2000f);
            float[] mb = m.Terrain.ToArray();
            m.Detonate(1, SalvoItem.Heavy, -1, new Vec2(1200f, 200f), -1);
            float[] ma = m.Terrain.ToArray();
            bool ok = true;
            for (int i = 0; i < mb.Length; i++) if (MathF.Abs(i + 0.5f - 1200f) >= 80f && ma[i] != mb[i]) ok = false;
            check("a heavy shell's crater stays inside its 80-unit radius", ok && ma[1200] < mb[1200] && Of(m, SalvoEventType.Crater).Count() == 1);
        }

        // ------------------------------------------------------------ falls

        private static void FallChecks(Action<string, bool> check)
        {
            // Blast below the cannon: out of damage reach (centre 55 away, edge 45 > 40) but the crater undermines it.
            SalvoMatch m = FlatMatch(Calm(), 300f, 1000f, 2000f);
            m.Detonate(1, SalvoItem.Basic, -1, new Vec2(1000f, 255f), -1);
            SalvoCannon c = m.Cannons[0];
            SalvoEvent fell = Of(m, SalvoEventType.Fell).SingleOrDefault();
            SalvoEvent dmg = Of(m, SalvoEventType.Damage).SingleOrDefault();
            check($"undermined cannon drops to the new ground (Y {c.Y:0.#})", fell != null && Near(fell.Value, 80f, 0.5f) && c.Y == m.Terrain.HeightAt(c.X));
            check("an 80-unit fall costs 16 health (2 per 10), credited to the shooter",
                dmg != null && dmg.Text == "fall" && Near(dmg.Value, 16f, 0.1f) && dmg.Source == 1 && Near(c.Health, 84f, 0.1f));

            var setups = Ffa(2);
            setups[0].Parachutes = 2;
            SalvoMatch p = FlatMatch(Calm(), 300f, setups, new[] { 1000f, 2000f });
            p.Detonate(1, SalvoItem.Basic, -1, new Vec2(1000f, 255f), -1);
            check("with a parachute the fall does no damage and uses one parachute",
                p.Cannons[0].Health == 100f && p.Cannons[0].Parachutes == 1 && Of(p, SalvoEventType.Fell).Single().Value2 == 1f && !Of(p, SalvoEventType.Damage).Any());

            SalvoMatch big = FlatMatch(Calm(), 300f, 1000f, 2000f);
            big.Detonate(1, SalvoItem.Nuke, -1, new Vec2(1000f, 130f), -1);
            check($"fall damage is capped at 30 (fell {Of(big, SalvoEventType.Fell).Single().Value:0})", Near(big.Cannons[0].Health, 70f, 0.1f));

            SalvoMatch small = FlatMatch(Calm(), 300f, 1000f, 2000f);
            small.Terrain.DigCrater(1000f, 340f, 41f); // shaves ~1 unit under the cannon
            small.Detonate(1, SalvoItem.Basic, -1, new Vec2(1500f, 300f), -1);
            check("a tiny settle is not a fall", !Of(small, SalvoEventType.Fell).Any() && small.Cannons[0].Health == 100f);
        }

        // ------------------------------------------------------------ damage and shields

        private static void DamageChecks(Action<string, bool> check)
        {
            float BlastDmg(float offset, float shield = 0f, SalvoItem item = SalvoItem.Basic)
            {
                var setups = Ffa(2);
                setups[0].Shield = shield;
                SalvoMatch m = FlatMatch(Calm(), 200f, setups, new[] { 1000f, 2000f });
                m.Detonate(1, item, -1, new Vec2(1000f + offset, 210f), -1);
                return Of(m, SalvoEventType.Damage).Where(e => e.Cannon == 0 && e.Text == "blast").Sum(e => e.Value + e.Value2);
            }
            check("direct hit: full 30", Near(BlastDmg(0f), 30f, 0.01f));
            check("blast touching the cannon's edge: full 30", Near(BlastDmg(10f), 30f, 0.01f));
            check("halfway to the blast edge: 15", Near(BlastDmg(30f), 15f, 0.01f));
            check("three quarters out: 7.5", Near(BlastDmg(40f), 7.5f, 0.01f));
            check("outside the radius: nothing", BlastDmg(51f) == 0f);
            check("heavy shell: 39 at the centre, still 19.5 at 50 out", Near(BlastDmg(0f, 0f, SalvoItem.Heavy), 39f, 0.01f) && Near(BlastDmg(50f, 0f, SalvoItem.Heavy), 19.5f, 0.01f));
            check("nuke: 60 at the centre", Near(BlastDmg(0f, 0f, SalvoItem.Nuke), 60f, 0.01f));

            var s = Ffa(2);
            s[0].Shield = 20f;
            SalvoMatch sm = FlatMatch(Calm(), 200f, s, new[] { 1000f, 2000f });
            sm.Detonate(1, SalvoItem.Basic, -1, new Vec2(1000f, 210f), -1);
            SalvoEvent d = Of(sm, SalvoEventType.Damage).First(e => e.Text == "blast");
            check("a 20-point shield soaks 20 of 30, health takes 10, shield breaks",
                Near(d.Value2, 20f, 0.01f) && Near(d.Value, 10f, 0.01f) && sm.Cannons[0].Shield == 0f && Of(sm, SalvoEventType.ShieldBroken).Count() == 1);

            var h = Ffa(2);
            h[0].Shield = 60f;
            SalvoMatch hm = FlatMatch(Calm(), 300f, h, new[] { 1000f, 2000f });
            hm.Detonate(1, SalvoItem.Basic, -1, new Vec2(1000f, 310f), -1);
            SalvoEvent hd = Of(hm, SalvoEventType.Damage).First(e => e.Text == "blast");
            check("a 60-point shield takes a direct hit (and the fall after) without losing health", hd.Value == 0f && Near(hd.Value2, 30f, 0.01f) && hm.Cannons[0].Health == 100f && hm.Cannons[0].Shield > 0f && !Of(hm, SalvoEventType.ShieldBroken).Any());
            check("damage dealt to an enemy is tallied for the shooter", hm.Cannons[1].DamageDealt >= 30f);
        }

        // ------------------------------------------------------------ cluster

        private static void ClusterChecks(Action<string, bool> check)
        {
            var setups = Ffa(2);
            setups[0].With(SalvoItem.Cluster, 1);
            SalvoMatch m = FlatMatch(Calm(), 200f, setups, new[] { 400f, 2200f });
            m.BeginVolley(Orders(2, 0, SalvoOrder.Shot(60f, 60f, SalvoItem.Cluster)));
            int guard = 0;
            while (!Of(m, SalvoEventType.Split).Any() && !m.VolleyDone && guard++ < 10000) m.Step();
            bool five = m.Shells.Count == 5 && m.Shells.All(s => s.IsBomblet && s.Item == SalvoItem.Cluster);
            SalvoEvent split = Of(m, SalvoEventType.Split).FirstOrDefault();
            float apexY = 210f + 20f * MathF.Sin(60f * ArenaMath.DegToRad);
            float vy = 0.6f * 850f * MathF.Sin(60f * ArenaMath.DegToRad);
            apexY += vy * vy / (2f * 300f);
            check($"a cluster splits into 5 bomblets at the top of its arc (y {split?.Position.Y:0} vs apex {apexY:0})",
                five && split != null && Near(split.Position.Y, apexY, 3f));
            while (!m.VolleyDone) m.Step();
            var blasts = Of(m, SalvoEventType.Blast).ToList();
            check("all 5 bomblets go off with 25-unit blasts, spread apart",
                blasts.Count == 5 && blasts.All(b => b.Value == 25f && b.Value2 == 15f) && blasts.Max(b => b.Position.X) - blasts.Min(b => b.Position.X) > 100f);
            check("the cluster was used up", m.Cannons[0].Count(SalvoItem.Cluster) == 0);

            m.FireVolley(Orders(2, 0, SalvoOrder.Shot(60f, 60f, SalvoItem.Cluster)));
            check("ordering an item you don't have is rejected and fires nothing",
                Of(m, SalvoEventType.OrderRejected).Count() == 1 && Of(m, SalvoEventType.Launched).Count() == 1);
        }

        // ------------------------------------------------------------ dirt

        private static void DirtChecks(Action<string, bool> check)
        {
            var setups = Ffa(2);
            setups[1].With(SalvoItem.Digout, 1);
            SalvoMatch m = FlatMatch(Calm(), 200f, setups, new[] { 600f, 1500f });
            m.Detonate(0, SalvoItem.DirtBall, -1, new Vec2(1500f, 205f), -1);
            SalvoCannon target = m.Cannons[1];
            check($"a dirt ball piles a mound and buries the cannon under it (ground {m.Terrain.HeightAt(1500f):0} over base {target.Y:0})",
                target.Buried && Of(m, SalvoEventType.Buried).Any(e => e.Cannon == 1 && e.Source == 0) && Of(m, SalvoEventType.Mound).Count() == 1);
            check("dirt does no damage", target.Health == 100f && !Of(m, SalvoEventType.Damage).Any());

            float over = m.Terrain.HeightAt(1500f);
            m.FireVolley(Orders(2, 1, SalvoOrder.Shot(135f, 60f)));
            check($"a buried cannon's shell bursts in place: no launch, no damage, but it digs 20 (from {over - target.Y:0} over it)",
                Of(m, SalvoEventType.Smothered).Count(e => e.Value == 20f) == 1 && !Of(m, SalvoEventType.Launched).Any() && !Of(m, SalvoEventType.Damage).Any()
                && Near(m.Terrain.HeightAt(1500f), over - 20f, 0.01f) && target.Buried);

            SalvoMatch digger = FlatMatch(Calm(), 200f, Ffa(2), new[] { 600f, 1500f });
            digger.Detonate(0, SalvoItem.DirtBall, -1, new Vec2(1500f, 205f), -1);
            int volleys = 0;
            while (digger.Cannons[1].Buried && volleys < 10) { digger.FireVolley(Orders(2, 1, SalvoOrder.Shot(135f, 60f))); volleys++; }
            check($"with no digout it shoots its way out (in {volleys} shots), and no lower than its base",
                !digger.Cannons[1].Buried && volleys == 2 && digger.Terrain.HeightAt(1500f) >= digger.Cannons[1].Y && !Of(digger, SalvoEventType.Fell).Any());

            m.FireVolley(Orders(2, 1, SalvoOrder.Use(SalvoItem.Digout)));
            check("digout clears the dirt and frees the cannon",
                !target.Buried && Of(m, SalvoEventType.DugOut).Count() == 1 && m.Terrain.HeightAt(1500f) <= target.Y && target.Count(SalvoItem.Digout) == 0);
            m.FireVolley(Orders(2, 1, SalvoOrder.Shot(135f, 60f)));
            check("once dug out it fires normally", Of(m, SalvoEventType.Launched).Count() == 1);

            // Fired for real: a dirt ball lobbed onto a cannon.
            var s2 = Ffa(2);
            s2[0].With(SalvoItem.DirtBall, 1);
            SalvoMatch real = FlatMatch(Calm(), 200f, s2, new[] { 500f, 1500f });
            float best = 0f, err = float.MaxValue;
            for (float p = 20f; p <= 100f; p += 0.25f)
                if (real.PreviewLanding(0, 45f, p, out Vec2 at) && MathF.Abs(at.X - 1500f) < err) { err = MathF.Abs(at.X - 1500f); best = p; }
            real.FireVolley(Orders(2, 0, SalvoOrder.Shot(45f, best, SalvoItem.DirtBall)));
            check("a fired dirt ball can bury its target", real.Cannons[1].Buried);

            // Wall
            var s3 = Ffa(2);
            s3[0].With(SalvoItem.DirtWall, 2);
            SalvoMatch w = FlatMatch(Calm(), 200f, s3, new[] { 1000f, 2000f });
            w.FireVolley(Orders(2, 0, SalvoOrder.Use(SalvoItem.DirtWall, 45f)));
            bool right = Enumerable.Range(1022, 14).All(i => w.Terrain[i] == 250f) && w.Terrain[1021] == 200f && w.Terrain[1036] == 200f && w.Terrain[1000] == 200f;
            check("dirt wall rises beside the cannon on the side it's aimed (50 high, 14 thick)", right && w.Cannons[0].Count(SalvoItem.DirtWall) == 1 && !w.Cannons[0].Buried);
            w.FireVolley(Orders(2, 0, SalvoOrder.Use(SalvoItem.DirtWall, 135f)));
            check("aimed left, the wall goes on the left", Enumerable.Range(964, 14).All(i => w.Terrain[i] == 250f));
            w.FireVolley(Orders(2, 0, SalvoOrder.Shot(10f, 50f)));
            SalvoEvent stop = Of(w, SalvoEventType.Blast).Single();
            check($"the wall stops a low shot (blast at x {stop.Position.X:0})", stop.Position.X >= 1020f && stop.Position.X <= 1040f);
        }

        // ------------------------------------------------------------ repair

        private static void RepairChecks(Action<string, bool> check)
        {
            var setups = Ffa(2);
            setups[0].With(SalvoItem.RepairKit, 3);
            SalvoMatch m = FlatMatch(Calm(), 200f, setups, new[] { 1000f, 2000f });
            m.Cannons[0].Health = 50f;
            m.FireVolley(Orders(2, 0, SalvoOrder.Use(SalvoItem.RepairKit)));
            check("repair kit restores 25 instead of firing", Near(m.Cannons[0].Health, 75f, 0.01f) && !Of(m, SalvoEventType.Launched).Any());
            m.Cannons[0].Health = 90f;
            m.FireVolley(Orders(2, 0, SalvoOrder.Use(SalvoItem.RepairKit)));
            check("repair is capped at full health (90 -> 100)", m.Cannons[0].Health == 100f && Near(Of(m, SalvoEventType.Repaired).Last().Value, 10f, 0.01f) && m.Cannons[0].Count(SalvoItem.RepairKit) == 1);
        }

        // ------------------------------------------------------------ rounds

        /// <summary>Best power for an angle to land near a target x (wind-aware, ignores cannons). Test aimer only.</summary>
        private static float AimPower(SalvoMatch m, int who, float angle, float targetX, out float err)
        {
            float best = 50f;
            err = float.MaxValue;
            for (float p = 5f; p <= 100f; p += 0.5f)
                if (m.PreviewLanding(who, angle, p, out Vec2 at) && MathF.Abs(at.X - targetX) < err) { err = MathF.Abs(at.X - targetX); best = p; }
            return best;
        }

        private static void RoundChecks(Action<string, bool> check)
        {
            SalvoMatch m = FlatMatch(Calm(), 200f, 700f, 1700f);
            m.Cannons[0].Health = 20f;
            m.Cannons[1].Health = 20f;
            float p0 = AimPower(m, 0, 45f, 1700f, out _), p1 = AimPower(m, 1, 135f, 700f, out _);
            m.FireVolley(new[] { SalvoOrder.Shot(45f, p0), SalvoOrder.Shot(135f, p1) });
            check($"two cannons knocking each other out in one volley is a draw ({m.Result})",
                m.RoundOver && m.Result.Draw && m.Result.Reason == "all out" && Of(m, SalvoEventType.CannonOut).Count() == 2);
            bool threw = false;
            try { m.BeginVolley(new SalvoOrder[2]); } catch (InvalidOperationException) { threw = true; }
            check("no volleys after the round is over", threw);

            var teams = new[] { new SalvoCannonSetup { Team = 0 }, new SalvoCannonSetup { Team = 1 }, new SalvoCannonSetup { Team = 0 }, new SalvoCannonSetup { Team = 1 } };
            SalvoMatch t = FlatMatch(Calm(), 200f, teams, new[] { 300f, 900f, 1500f, 2100f });
            t.Cannons[0].Health = 1f;
            t.Detonate(1, SalvoItem.Basic, -1, t.Cannons[0].Centre, 0);
            t.FireVolley(new SalvoOrder[4]);
            check("one team losing a cannon doesn't end the round", !t.RoundOver && Of(t, SalvoEventType.CannonOut).Count() == 1);
            t.Cannons[1].Health = 1f; t.Cannons[3].Health = 1f;
            t.Detonate(2, SalvoItem.Basic, -1, t.Cannons[1].Centre, 1);
            t.Detonate(2, SalvoItem.Basic, -1, t.Cannons[3].Centre, 3);
            t.FireVolley(new SalvoOrder[4]);
            check($"team round end: team 0 wins when team 1 is all out ({t.Result})",
                t.RoundOver && !t.Result.Draw && t.Result.WinnerTeam == 0 && t.Result.Survivors.SequenceEqual(new[] { 2 }) && t.Cannons[2].Kills == 2);

            var lim = new SalvoConfig { TurnLimit = 3 };
            SalvoMatch l = FlatMatch(lim, 200f, 500f, 1500f);
            l.Cannons[1].Health = 60f;
            for (int i = 0; i < 3; i++) l.FireVolley(new SalvoOrder[2]);
            check("turn limit: the round ends and most health left wins", l.RoundOver && l.Result.Reason == "turn limit" && l.Result.WinnerTeam == 0 && l.Turn == 3);
        }

        // ------------------------------------------------------------ determinism, a full match, speed

        /// <summary>A 4-cannon free-for-all where each cannon aims (wind-aware, with seeded wobble) at its nearest enemy.</summary>
        private static SalvoMatch PlayMatch(int seed, int changeTurn = -1, List<double> volleyMs = null)
        {
            var cfg = new SalvoConfig();
            var setups = Ffa(4);
            foreach (SalvoCannonSetup s in setups) s.With(SalvoItem.Heavy, 2).With(SalvoItem.Cluster, 1).With(SalvoItem.RepairKit, 1);
            var m = new SalvoMatch(cfg, seed, setups);
            var wobble = new SalvoRandom(seed * 31 + 5);
            while (!m.RoundOver)
            {
                var orders = new SalvoOrder[4];
                foreach (SalvoCannon c in m.Cannons)
                {
                    if (!c.Alive) continue;
                    SalvoCannon target = m.Cannons.Where(k => k.Alive && k.Team != c.Team).OrderBy(k => MathF.Abs(k.X - c.X)).First();
                    bool right = target.X > c.X;
                    float bestAng = 45f, bestPow = 50f, bestErr = float.MaxValue;
                    foreach (float a in new[] { 40f, 55f, 70f })
                    {
                        float ang = right ? a : 180f - a;
                        float pow = AimPower(m, c.Index, ang, target.X, out float err);
                        if (err < bestErr) { bestErr = err; bestAng = ang; bestPow = pow; }
                    }
                    SalvoItem item = SalvoItem.Basic;
                    if (c.Health < 40f && c.Count(SalvoItem.RepairKit) > 0) item = SalvoItem.RepairKit;
                    else if (c.Count(SalvoItem.Heavy) > 0 && m.Turn % 3 == 0) item = SalvoItem.Heavy;
                    else if (c.Count(SalvoItem.Cluster) > 0 && m.Turn == 5) item = SalvoItem.Cluster;
                    float power = bestPow + (wobble.NextFloat() * 2f - 1f) * 3f;
                    if (m.Turn == changeTurn && c.Index == 0) power += 1f;
                    orders[c.Index] = SalvoOrder.Shot(bestAng, power, item);
                }
                var sw = Stopwatch.StartNew();
                m.FireVolley(orders);
                volleyMs?.Add(sw.Elapsed.TotalMilliseconds);
            }
            return m;
        }

        private static void DeterminismAndSpeed(Action<string, bool> check)
        {
            SalvoMatch a = PlayMatch(11), b = PlayMatch(11), c = PlayMatch(11, changeTurn: 1);
            Console.WriteLine($"   seed 11: {a.StateHash():X16}, again: {b.StateHash():X16}, power +1 on turn 1: {c.StateHash():X16}");
            check("StateHash is equal across two runs", a.StateHash() == b.StateHash() && a.Events.Count == b.Events.Count);
            check("StateHash differs after one changed order", a.StateHash() != c.StateHash());
            var fresh1 = new SalvoMatch(new SalvoConfig(), 5, Ffa(3));
            var fresh2 = new SalvoMatch(new SalvoConfig(), 5, Ffa(3));
            var fresh3 = new SalvoMatch(new SalvoConfig(), 6, Ffa(3));
            check("StateHash covers the starting state (same seed equal, other seed differs)", fresh1.StateHash() == fresh2.StateHash() && fresh1.StateHash() != fresh3.StateHash());

            var ms = new List<double>();
            int byLimit = 0, total = 0, turnSum = 0;
            bool allFinished = true;
            for (int seed = 1; seed <= 8; seed++)
            {
                SalvoMatch m = PlayMatch(seed, volleyMs: ms);
                total++;
                turnSum += m.Result.Turns;
                if (m.Result.Reason == "turn limit") byLimit++;
                if (!m.RoundOver || m.Result.Turns > m.Config.TurnLimit) allFinished = false;
                if (seed <= 3) Console.WriteLine($"   seed {seed}: {m.Result}, {m.Events.Count} events");
            }
            check($"seeded 4-cannon matches finish within the turn limit (8 seeds, avg {turnSum / (float)total:0.0} volleys, {byLimit} by the limit)", allFinished && byLimit == 0);
            double avg = ms.Average(), max = ms.Max();
            Console.WriteLine($"   {ms.Count} volleys: avg {avg:0.00} ms, max {max:0.00} ms");
            check("a volley resolves in well under 50 ms (max under 10 ms)", max < 10.0);
        }
    }
}
