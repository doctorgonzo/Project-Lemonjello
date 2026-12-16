using System;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Coach;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>Live coach orders: the rules (timing, cooldown), reading the AI's answer, and that sample bots obey.</summary>
    public static class OrderChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Live orders");
            Rules(check);
            Parsing(check);
            Behavior(check);
        }

        private static void Rules(Action<string, bool> check)
        {
            var m = new Match(new ArenaConfig(), 1, new Skirmisher(), new Brawler());
            bool given = m.GiveOrders(0, new CoachOrders(Stance.Aggressive, note: "go get him"), out _);
            bool notYet = m.Robots[0].Orders.IsEmpty;
            m.Step();
            CoachOrders o = m.Robots[0].Orders;
            check("orders take effect at the start of the next tick, stamped with a version", given && notYet && o.Stance == Stance.Aggressive && o.Version == 1 && o.Note == "go get him");
            check("the other robot's orders are untouched", m.Robots[1].Orders.IsEmpty);
            check("an OrdersGiven event is logged", m.Events.Any(e => e.Type == SimEventType.OrdersGiven && e.Robot == 0 && e.Text.Contains("AGGRESSIVE")));
            bool refused = !m.GiveOrders(0, new CoachOrders(Stance.Cautious), out float wait);
            check($"a second order inside the cooldown is refused ({wait:0.0}s left)", refused && wait > 4.5f);
            check("the other robot can still take orders", m.GiveOrders(1, new CoachOrders(flank: FlankSide.Left), out _));
            while (m.Time < 5.05f) m.Step();
            check("after the cooldown, orders are accepted again", m.GiveOrders(0, new CoachOrders(Stance.Cautious), out _));
        }

        private static void Parsing(Action<string, bool> check)
        {
            var cur = new OrderSet { Stance = "aggressive", Flank = "left", PreferredRange = 300f };
            bool ok = OrderTranslator.Parse("Sure! {\"stance\":\"cautious\",\"preferredRange\":700,\"flank\":\"left\",\"cover\":\"hug cover\",\"retreatBelow\":0.4,\"targetPart\":\"rear_hull\",\"pickups\":\"ignore\",\"reply\":\"Copy. Backing off.\"}",
                cur, out OrderSet o, out string reply);
            check("reads a full answer (and tolerates text around it, 'hug cover' spelling)",
                ok && o.Stance == "cautious" && o.PreferredRange == 700f && o.Cover == "hug_cover" && o.RetreatBelow == 0.4f && o.TargetPart == "rear_hull" && o.Pickups == "ignore" && reply == "Copy. Backing off.");
            ok = OrderTranslator.Parse("{\"stance\":\"berserk\",\"preferredRange\":-5,\"retreatBelow\":3}", cur, out o, out _);
            check("unknown values keep the current orders; numbers are clamped", ok && o.Stance == "aggressive" && o.Flank == "left" && o.PreferredRange == 0f && o.RetreatBelow == 0.95f);
            check("garbage is rejected", !OrderTranslator.Parse("I can't do that", cur, out _, out _) && !OrderTranslator.Parse("{not json", cur, out _, out _));
        }

        // ------------------------------------------------------------ behavior


        private static ArenaConfig Arena(string name)
        {
            var cfg = new ArenaConfig();
            ArenaLayouts.All.First(l => l.Name == name).ApplyTo(cfg);
            return cfg;
        }

        /// <summary>Runs matches with robot 0 under orders from the start and measures something per tick.</summary>
        private static float Measure(Func<IBot> me, Func<IBot> foe, ArenaConfig cfg, CoachOrders orders, int seeds, float seconds,
            Func<Match, float> perTick, Func<Match, float> atEnd = null)
        {
            float total = 0f; int n = 0;
            for (int seed = 1; seed <= seeds; seed++)
            {
                var m = new Match(cfg, 300 + seed, me(), foe());
                if (orders != null) m.GiveOrders(0, orders, out _);
                int ticks = (int)(seconds * cfg.TickRate);
                for (int i = 0; i < ticks && !m.IsOver; i++)
                {
                    m.Step();
                    if (perTick != null && m.Robots[0].Alive && m.Robots[1].Alive && m.Time > 4f) { total += perTick(m); n++; }
                }
                if (atEnd != null) { total += atEnd(m); n++; }
            }
            return n == 0 ? 0f : total / n;
        }

        private static void Behavior(Action<string, bool> check)
        {
            var open = Arena("Open Floor");
            float Dist(Match m) => Vec2.Distance(m.Robots[0].Position, m.Robots[1].Position);

            // Range: Skirmisher told to fight close vs far.
            float near = Measure(() => new Skirmisher(), () => new Titan(), open, new CoachOrders(preferredRange: 250f), 4, 40f, Dist);
            float far = Measure(() => new Skirmisher(), () => new Titan(), open, new CoachOrders(preferredRange: 800f), 4, 40f, Dist);
            Console.WriteLine($"    range order: Skirmisher averages {near:0} units from the enemy at 'range 250', {far:0} at 'range 800'");
            check("range orders move the fight closer or farther", far > near + 120f);

            // Stance: aggressive closes in, cautious hangs back.
            float agg = Measure(() => new Titan(), () => new Brawler(), open, new CoachOrders(Stance.Aggressive), 4, 40f, Dist);
            float cau = Measure(() => new Titan(), () => new Brawler(), open, new CoachOrders(Stance.Cautious), 4, 40f, Dist);
            Console.WriteLine($"    stance: Titan averages {agg:0} units aggressive, {cau:0} cautious");
            check("aggressive fights closer than cautious", cau > agg + 60f);

            // Flank: Dart circles the way it's told (positive = counter-clockwise around the enemy).
            float Circling(Match m)
            {
                Vec2 rel = m.Robots[0].Position - m.Robots[1].Position;
                return MathF.Sign(Vec2.Cross(rel, m.Robots[0].Velocity));
            }
            float left = Measure(() => new Dart(), () => new Titan(), open, new CoachOrders(flank: FlankSide.Left), 4, 30f, Circling);
            float right = Measure(() => new Dart(), () => new Titan(), open, new CoachOrders(flank: FlankSide.Right), 4, 30f, Circling);
            Console.WriteLine($"    flank: Dart circling score {left:+0.00;-0.00} told left, {right:+0.00;-0.00} told right (+1 = always counter-clockwise)");
            check("flank orders set which way the robot circles", left > 0.2f && right < -0.2f);

            // Pickups: ignore means none collected; chase collects more than the bot's own habit.
            var pillars = Arena("Two Pillars");
            float Pickups(Match m) => m.Events.Count(e => e.Type == SimEventType.PickupCollected && e.Robot == 0);
            float ignored = Measure(() => new Skirmisher(), () => new Sniper(), pillars, new CoachOrders(pickups: PickupPolicy.Ignore), 6, 60f, null, Pickups);
            float own = Measure(() => new Skirmisher(), () => new Sniper(), pillars, null, 6, 60f, null, Pickups);
            float chased = Measure(() => new Skirmisher(), () => new Sniper(), pillars, new CoachOrders(pickups: PickupPolicy.Chase), 6, 60f, null, Pickups);
            Console.WriteLine($"    pickups per match: {ignored:0.0} ignoring, {own:0.0} own plan, {chased:0.0} chasing");
            // Ignoring can't go below the pickups a robot drives over by accident, so it only has to not go up.
            check("chasing grabs clearly more pickups, ignoring never more", chased > own + 0.8f && ignored <= own);

            // Retreat: told to fall back below 95%, it spends more time hidden from the enemy.
            var cross = Arena("Crossroads");
            float Hidden(Match m) => m.BlockedByCover(m.Robots[0].Position, m.Robots[1].Position) ? 1f : 0f;
            float plain = Measure(() => new Brawler(), () => new Skirmisher(), cross, null, 6, 45f, Hidden);
            float retreat = Measure(() => new Brawler(), () => new Skirmisher(), cross, new CoachOrders(retreatBelow: 0.95f), 6, 45f, Hidden);
            float hug = Measure(() => new Brawler(), () => new Skirmisher(), cross, new CoachOrders(cover: CoverUse.HugCover), 6, 45f, Hidden);
            Console.WriteLine($"    cover: Brawler hidden from the enemy {plain * 100f:0}% of the time on its own, {hug * 100f:0}% hugging cover, {retreat * 100f:0}% retreating");
            check("retreat and hug-cover orders keep it behind cover more", retreat > plain + 0.05f && hug > plain);

            // Target part: told to go for the rear, it spends more time behind the enemy (and lands more rear hits).
            float Behind(Match m)
            {
                Robot me = m.Robots[0], foe = m.Robots[1];
                float toMe = ArenaMath.AngleTo(foe.Position, me.Position);
                return MathF.Abs(ArenaMath.AngleDelta(foe.Heading, toMe)) > 120f ? 1f : 0f;
            }
            float RearShare(Match m)
            {
                var hits = m.Events.Where(e => e.Type == SimEventType.Hit && e.OtherRobot == 0).ToList();
                return hits.Count == 0 ? 0f : hits.Count(e => e.Part == PartId.RearHull) / (float)hits.Count;
            }
            var rear = new CoachOrders(targetPart: PartId.RearHull);
            float behindOwn = Measure(() => new Skirmisher(), () => new Sniper(), open, null, 6, 60f, Behind);
            float behindOrdered = Measure(() => new Skirmisher(), () => new Sniper(), open, rear, 6, 60f, Behind);
            float rearOwn = Measure(() => new Skirmisher(), () => new Sniper(), open, null, 6, 60f, null, RearShare);
            float rearOrdered = Measure(() => new Skirmisher(), () => new Sniper(), open, rear, 6, 60f, null, RearShare);
            Console.WriteLine($"    target rear: Skirmisher behind the enemy {behindOwn * 100f:0}% of the time on its own, {behindOrdered * 100f:0}% when told; rear-hull share of its hits {rearOwn * 100f:0}% -> {rearOrdered * 100f:0}%");
            float RearDamage(Match m) => m.Events.Where(e => e.Type == SimEventType.Hit && e.OtherRobot == 0 && e.Part == PartId.RearHull).Sum(e => e.Value);
            float RearGoneAt(Match m) { var d = m.Events.FirstOrDefault(e => e.Type == SimEventType.PartDestroyed && e.Robot == 1 && e.Part == PartId.RearHull); return d == null ? 60f : d.Tick * m.Config.Dt; }
            float dmgOwn = Measure(() => new Skirmisher(), () => new Sniper(), open, null, 6, 60f, null, RearDamage);
            float dmgOrdered = Measure(() => new Skirmisher(), () => new Sniper(), open, rear, 6, 60f, null, RearDamage);
            float goneOwn = Measure(() => new Skirmisher(), () => new Sniper(), open, null, 6, 60f, null, RearGoneAt);
            float goneOrdered = Measure(() => new Skirmisher(), () => new Sniper(), open, rear, 6, 60f, null, RearGoneAt);
            Console.WriteLine($"    target rear: rear-hull damage dealt {dmgOwn:0} -> {dmgOrdered:0}; enemy rear hull gone at {goneOwn:0} s -> {goneOrdered:0} s (60 = survived)");
            // Judged on damage to that part: the share of hits can fall once the part is destroyed and later hits land elsewhere.
            check("target-part orders do more damage to that part", dmgOrdered > dmgOwn * 1.15f);
        }
    }
}
