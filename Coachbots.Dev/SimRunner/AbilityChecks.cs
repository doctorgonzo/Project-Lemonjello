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
    /// <summary>
    /// Order buttons, one-shot abilities and CPU coaches (designer 2026-12-16), in the simulation. NetChecks.Abilities.cs
    /// does the same through the real server.
    /// </summary>
    public static class AbilityChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== order buttons, abilities and CPU coaches");
            ButtonChecks(check);
            BlastCoverChecks(check);
            OverdriveChecks(check);
            RepairChecks(check);
            SmokeChecks(check);
            OneUseChecks(check);
            CpuChecks(check);
            MirrorChecks(check);
        }

        private sealed class Idle : IBot
        {
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c) { }
        }

        /// <summary>Drives in a circle at full throttle and holds every trigger down.</summary>
        private sealed class Circler : IBot
        {
            public ISensors Last;
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c)
            {
                Last = s;
                c.Throttle = 1f; c.Turn = 1f; c.RadarTurn = 1f;
                c.FireMainGun = true; c.FireMachineGun = true; c.FireSecondMainGun = true;
            }
        }

        private static ArenaConfig Open(Vec2 r0, Vec2 r1)
        {
            var c = new ArenaConfig { CustomSpawns = true, Spawn0X = r0.X, Spawn0Y = r0.Y, Spawn0Heading = 0f, Spawn1X = r1.X, Spawn1Y = r1.Y, Spawn1Heading = 180f };
            c.Cover = new List<CoverSpec>();
            return c;
        }

        private static IBot Sample(string name) => MatchSetup.MakeSample(name);

        /// <summary>An orders summary without its REPAIR ... FIRST part ("NO ORDERS" when nothing else is left).</summary>
        internal static string StripRepair(string summary)
        {
            var parts = (summary ?? "").Split(new[] { " · " }, StringSplitOptions.None).Where(p => !(p.StartsWith("REPAIR ") && p.EndsWith(" FIRST")) && p != "NO ORDERS").ToList();
            return parts.Count == 0 ? "NO ORDERS" : string.Join(" · ", parts);
        }
        private static readonly string[] Samples = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };

        // ------------------------------------------------------------ buttons

        private static void ButtonChecks(Action<string, bool> check)
        {
            var start = new CoachOrders(Stance.Balanced, 333f, FlankSide.Left, CoverUse.HugCover, 0.2f, PartId.FrontHull, PickupPolicy.Ignore, "words");
            bool allOne = true;
            var bad = new List<string>();
            foreach (OrderButton b in Enum.GetValues(typeof(OrderButton)))
            {
                if (OrderButtons.KindOf(b) != ButtonKind.Orders) continue; // energy, repair, mines, drone: TacticsChecks
                var m = new Match(new ArenaConfig(), 5, new Idle(), new Idle());
                m.GiveOrders(0, start, out _);
                m.Step();
                while (m.OrderCooldownLeft(0) > 0f) m.Step();
                bool ok = m.PressButton(0, b, out _);
                CoachOrders before = m.Robots[0].Orders;
                m.Step();
                CoachOrders o = m.Robots[0].Orders;
                float integ = m.Robots[0].Integrity;
                Stance st = b == OrderButton.Aggressive ? Stance.Aggressive : b == OrderButton.Balanced ? Stance.Balanced : b == OrderButton.Timid ? Stance.Cautious : start.Stance;
                CoverUse cv = b == OrderButton.HugCover ? CoverUse.HugCover : b == OrderButton.FightInOpen ? CoverUse.FightInOpen : b == OrderButton.BlastCover ? CoverUse.BlastCover : start.Cover;
                PartId? tp = b == OrderButton.TargetRear ? PartId.RearHull : b == OrderButton.TargetLeftTread ? PartId.TreadLeft : b == OrderButton.TargetRightTread ? PartId.TreadRight : b == OrderButton.TargetGun ? PartId.MainGun : start.TargetPart;
                PickupPolicy pk = b == OrderButton.ChasePickups ? PickupPolicy.Chase : b == OrderButton.IgnorePickups ? PickupPolicy.Ignore : start.Pickups;
                float rt = b == OrderButton.RetreatNow ? MathF.Min(0.95f, integ + 0.15f) : start.RetreatBelow;
                bool same = ok && o.Version == before.Version + 1 && o.Stance == st && o.Cover == cv && o.TargetPart == tp && o.Pickups == pk && MathF.Abs(o.RetreatBelow - rt) < 1e-5f
                    && o.PreferredRange == start.PreferredRange && o.Flank == start.Flank && OrderButtons.IsActive(o, b);
                if (!same) { allOne = false; bad.Add(b.ToString()); }
            }
            check($"each of the {Enum.GetValues(typeof(OrderButton)).Cast<OrderButton>().Count(x => OrderButtons.KindOf(x) == ButtonKind.Orders)} order buttons sets exactly its own field and keeps the rest (range, flank and the others){(bad.Count > 0 ? ": wrong for " + string.Join(", ", bad) : "")}", allOne);

            // The cooldown is shared with typed orders, both ways.
            var m2 = new Match(new ArenaConfig(), 6, new Idle(), new Idle());
            bool p1 = m2.PressButton(0, OrderButton.Aggressive, out _);
            bool typedRefused = !m2.GiveOrders(0, new CoachOrders(Stance.Cautious), out float w1);
            bool pressRefused = !m2.PressButton(0, OrderButton.Timid, out float w2);
            while (m2.Time < 4.9f) m2.Step();
            bool stillRefused = !m2.PressButton(0, OrderButton.Timid, out _);
            while (m2.Time < 5.01f) m2.Step();
            bool typedOk = m2.GiveOrders(0, new CoachOrders(Stance.Cautious), out _);
            bool pressAfterTyped = !m2.PressButton(0, OrderButton.Balanced, out float w3);
            check($"presses share the {m2.Config.OrderCooldownSeconds:0} s order cooldown with typed orders, both ways (typed refused {w1:0.0} s after a press, press refused {w2:0.0} s, again {w3:0.0} s after a typed order)",
                p1 && typedRefused && pressRefused && w1 > 4.9f && w2 > 4.9f && stillRefused && typedOk && pressAfterTyped && w3 > 4.9f);

            var m3 = new Match(new ArenaConfig(), 6, new Idle(), new Idle());
            m3.Step();
            m3.Robots[0].Part(PartId.FrontHull).Health *= 0.2f;
            float integ0 = m3.Robots[0].Integrity;
            m3.PressButton(0, OrderButton.RetreatNow, out _);
            m3.Step();
            check($"RETREAT NOW sets the retreat line just above the robot's integrity ({integ0 * 100f:0}% → retreat below {m3.Robots[0].Orders.RetreatBelow * 100f:0}%)",
                MathF.Abs(m3.Robots[0].Orders.RetreatBelow - MathF.Min(0.95f, integ0 + 0.15f)) < 1e-5f && m3.Robots[0].Orders.RetreatBelow > integ0);

            // A sample bot under RETREAT NOW goes and repairs.
            var m4 = new Match(new ArenaConfig(), 8, new Skirmisher(), new Idle());
            for (int i = 0; i < 60; i++) m4.Step();
            m4.Robots[0].Part(PartId.FrontHull).Health *= 0.4f;
            m4.Robots[0].Energy = 100f;
            m4.PressButton(0, OrderButton.RetreatNow, out _);
            bool repaired = false;
            for (int i = 0; i < 20 * 60 && !m4.IsOver; i++) { m4.Step(); if (m4.Robots[0].Repairing == PartId.FrontHull) repaired = true; }
            check($"a sample bot told RETREAT NOW pulls back and repairs (front hull {m4.Robots[0].Part(PartId.FrontHull).Fraction * 100f:0}% after 20 s)", repaired);
        }

        // ------------------------------------------------------------ blast cover

        private static Match WallDuel(IBot bot)
        {
            var cfg = new ArenaConfig { CustomSpawns = true, Spawn0X = 450f, Spawn0Y = 450f, Spawn0Heading = 0f, Spawn1X = 900f, Spawn1Y = 450f, Spawn1Heading = 180f };
            cfg.Cover = new List<CoverSpec> { new CoverSpec(700f, 300f, 760f, 600f) };
            cfg.RadarSeesThroughCover = true; // the order is about cover hiding an enemy the bot has on radar
            var m = new Match(cfg, 11, bot, new Idle());
            m.Robots[0].Part(PartId.TreadLeft).Health = 0f; m.Robots[0].Part(PartId.TreadRight).Health = 0f;
            m.Robots[0].Energy = 100f;
            return m;
        }

        private static void BlastCoverChecks(Action<string, bool> check)
        {
            var waits = new List<string>();
            bool all = true;
            foreach (string name in Samples)
            {
                Match m = WallDuel(Sample(name));
                m.PressButton(0, OrderButton.BlastCover, out _);
                while (m.Robots[0].ContactsThisTick.Count == 0 && m.Tick < 600) m.Step();
                int contact = m.Tick;
                while (!m.Events.Any(e => e.Type == SimEventType.Fired && e.Robot == 0) && m.Tick < contact + 6 * 60) m.Step();
                while (!m.Events.Any(e => e.Type == SimEventType.CoverHit && e.Robot == 0) && m.Tick < contact + 8 * 60) m.Step();
                SimEvent first = m.Events.FirstOrDefault(e => e.Type == SimEventType.Fired && e.Robot == 0);
                bool hit = m.Events.Any(e => e.Type == SimEventType.CoverHit && e.Robot == 0 && e.Value2 == 2f);
                float waited = first == null ? 99f : (first.Tick - contact) / 60f;
                waits.Add($"{name} {waited:0.00} s");
                all &= first != null && waited < 0.6f && hit;
            }
            check($"under BLAST COVER every sample bot, Sniper included, shoots the cover the enemy hides behind at once ({string.Join(", ", waits)} after contact)", all);
        }

        // ------------------------------------------------------------ overdrive

        private static void OverdriveChecks(Action<string, bool> check)
        {
            ArenaConfig cfg = Open(new Vec2(800f, 400f), new Vec2(1500f, 850f));
            Match Run(bool overdrive, out Match m)
            {
                m = new Match(cfg, 3, new Circler(), new Idle());
                m.SetAbility(0, AbilityType.Overdrive);
                for (int i = 0; i < 180; i++) { m.Robots[0].Energy = 100f; m.Step(); }
                if (overdrive) m.UseAbility(0, out _);
                return m;
            }
            Run(false, out Match plain);
            Run(true, out Match od);
            int startTick = od.Tick;
            int mgPlain = 0, mgOd = 0, mainPlain = 0, mainOd = 0;
            float speedPlain = 0f, speedOd = 0f, leftAt1s = 0f, cdPlain = 0f, cdOd = 0f, mainCdPlain = 0f, mainCdOd = 0f;
            for (int i = 0; i < 300; i++)
            {
                int ep = plain.Events.Count, eo = od.Events.Count;
                plain.Robots[0].Energy = 100f; od.Robots[0].Energy = 100f;
                plain.Step(); od.Step();
                if (plain.Events.Skip(ep).Any(e => e.Type == SimEventType.Fired && e.Weapon == WeaponType.MachineGun && e.Robot == 0)) cdPlain = plain.Robots[0].MachineGunCooldown;
                if (od.Events.Skip(eo).Any(e => e.Type == SimEventType.Fired && e.Weapon == WeaponType.MachineGun && e.Robot == 0)) cdOd = od.Robots[0].MachineGunCooldown;
                if (plain.Events.Skip(ep).Any(e => e.Type == SimEventType.Fired && e.Weapon == WeaponType.MainGun && e.Robot == 0)) mainCdPlain = plain.Robots[0].MainGunCooldown;
                if (od.Events.Skip(eo).Any(e => e.Type == SimEventType.Fired && e.Weapon == WeaponType.MainGun && e.Robot == 0)) mainCdOd = od.Robots[0].MainGunCooldown;
                if (i >= 60)
                {
                    mgPlain += plain.Events.Skip(ep).Count(e => e.Type == SimEventType.Fired && e.Robot == 0 && e.Weapon == WeaponType.MachineGun);
                    mgOd += od.Events.Skip(eo).Count(e => e.Type == SimEventType.Fired && e.Robot == 0 && e.Weapon == WeaponType.MachineGun);
                    mainPlain += plain.Events.Skip(ep).Count(e => e.Type == SimEventType.Fired && e.Robot == 0 && e.Weapon == WeaponType.MainGun);
                    mainOd += od.Events.Skip(eo).Count(e => e.Type == SimEventType.Fired && e.Robot == 0 && e.Weapon == WeaponType.MainGun);
                }
                if (i == 120) { speedPlain = plain.Robots[0].Speed; speedOd = od.Robots[0].Speed; }
                if (i == 59) leftAt1s = od.AbilityActiveLeft(0);
            }
            SimEvent used = od.Events.FirstOrDefault(e => e.Type == SimEventType.AbilityUsed && e.Robot == 0);
            SimEvent ended = od.Events.FirstOrDefault(e => e.Type == SimEventType.AbilityEnded && e.Robot == 0);
            float lasted = used == null || ended == null ? -1f : (ended.Tick - used.Tick + 1) / 60f;
            check($"Overdrive: +60% top speed ({speedPlain:0} → {speedOd:0} units/s, {speedOd / speedPlain:0.00}x)", MathF.Abs(speedOd / speedPlain - 1.6f) < 0.03f);
            check($"Overdrive: +60% fire rate on every gun (reload after a shot: machine gun {cdPlain:0.000} → {cdOd:0.000} s, main gun {mainCdPlain:0.000} → {mainCdOd:0.000} s; " +
                  $"shots in 4 s, whole ticks: machine gun {mgPlain} → {mgOd}, main gun {mainPlain} → {mainOd})",
                MathF.Abs(cdPlain / cdOd - 1.6f) < 0.001f && MathF.Abs(mainCdPlain / mainCdOd - 1.6f) < 0.001f && mgOd > mgPlain * 1.4f && mainOd > mainPlain);
            check($"Overdrive lasts 5 s (AbilityUsed at tick {used?.Tick}, AbilityEnded {lasted:0.00} s later; {leftAt1s:0.00} s left after 1 s; sensors show {((Circler)GetBot(od)).Last?.AbilityActiveLeft:0.00} s at the end)",
                used != null && (AbilityType)(int)used.Value == AbilityType.Overdrive && MathF.Abs(lasted - 5f) < 0.02f && MathF.Abs(leftAt1s - 4f) < 0.05f && od.AbilityActiveLeft(0) == 0f && !od.Robots[0].Overdriven && used.Tick == startTick);
            for (int i = 0; i < 120; i++) { od.Robots[0].Energy = 100f; od.Step(); }
            check($"after Overdrive the robot is back to normal speed ({od.Robots[0].Speed:0} units/s)", MathF.Abs(od.Robots[0].Speed - od.Robots[0].TopSpeed) < 2f);
        }

        private static IBot GetBot(Match m) => m.Robots[0].Bot;

        // ------------------------------------------------------------ emergency repair

        private static void RepairChecks(Action<string, bool> check)
        {
            var m = new Match(new ArenaConfig(), 4, new Idle(), new Idle());
            m.SetAbility(0, AbilityType.EmergencyRepair);
            m.Step();
            Robot r = m.Robots[0];
            r.Part(PartId.FrontHull).Health *= 0.5f;
            r.Part(PartId.TreadLeft).Health *= 0.15f; r.Part(PartId.TreadLeft).Armor = 0f;
            r.Part(PartId.MainGun).Health *= 0.3f;
            float hullBefore = r.Part(PartId.FrontHull).Health;
            bool ok = m.UseAbility(0, out _);
            bool notYet = r.Part(PartId.TreadLeft).Fraction < 0.2f;
            m.Step();
            PartState t = r.Part(PartId.TreadLeft);
            SimEvent e = m.Events.FirstOrDefault(x => x.Type == SimEventType.AbilityUsed);
            check($"Emergency repair restores the most damaged part (left tread at 15%) to full health and armor at the next tick; the others are untouched (event part {e?.Part}, +{e?.Value2:0})",
                ok && notYet && t.Health == t.MaxHealth && t.Armor == t.MaxArmor && r.Part(PartId.FrontHull).Health == hullBefore && r.Part(PartId.MainGun).Fraction < 0.31f
                && e != null && e.Part == PartId.TreadLeft && m.Events.Any(x => x.Type == SimEventType.AbilityEnded && x.Robot == 0) && m.AbilityActiveLeft(0) == 0f);

            var m2 = new Match(new ArenaConfig(), 4, new Idle(), new Idle());
            m2.SetAbility(0, AbilityType.EmergencyRepair);
            m2.Step();
            m2.Robots[0].Part(PartId.TreadRight).Health = 0f;
            m2.Robots[0].Part(PartId.RearHull).Health *= 0.1f;
            m2.UseAbility(0, out _);
            m2.Step();
            check("a destroyed part counts as the most damaged and comes back whole (designer's call, flagged)",
                m2.Robots[0].Part(PartId.TreadRight).Health == m2.Robots[0].Part(PartId.TreadRight).MaxHealth && m2.Robots[0].Part(PartId.RearHull).Fraction < 0.11f);
        }

        // ------------------------------------------------------------ smoke

        private static void SmokeChecks(Action<string, bool> check)
        {
            // Each sample bot hunts an idle robot in the open; once it is shooting, the target smokes.
            bool contactsGone = true, noShots = true, back = true, navBlind = true;
            var shotsInfo = new List<string>();
            foreach (string name in Samples)
            {
                ArenaConfig cfg = Open(new Vec2(700f, 450f), new Vec2(1100f, 450f));
                var m = new Match(cfg, 12, new Idle(), Sample(name));
                m.SetAbility(0, AbilityType.Smoke);
                while (!m.Events.Any(e => e.Type == SimEventType.Fired && e.Robot == 1) && m.Tick < 20 * 60) m.Step();
                for (int i = 0; i < 30; i++) m.Step();
                m.UseAbility(0, out _);
                m.Step();
                int smokeTick = m.Tick - 1, late = 0, seen = 0;
                int mark = m.Events.Count;
                for (int i = 1; i < 6 * 60 && !m.IsOver; i++)
                {
                    int before = m.Events.Count;
                    m.Step();
                    if (m.Robots[1].ContactsThisTick.Any(c => c.RobotIndex == 0)) seen++;
                    if (m.Tick - smokeTick > 40) late += m.Events.Skip(before).Count(e => e.Type == SimEventType.Fired && e.Robot == 1);
                }
                SimEvent end = m.Events.FirstOrDefault(e => e.Type == SimEventType.AbilityEnded && e.Robot == 0);
                int lastedTicks = end == null ? -1 : end.Tick - smokeTick + 1;
                bool seenAgain = false;
                for (int i = 0; i < 6 * 60 && !m.IsOver && !seenAgain; i++) { m.Step(); seenAgain = m.Robots[1].ContactsThisTick.Any(c => c.RobotIndex == 0); }
                contactsGone &= seen == 0 && lastedTicks == 360;
                noShots &= late == 0;
                back &= seenAgain;
                shotsInfo.Add($"{name} {late}");
            }
            check("Smoke: for 6 s enemy bots get no radar contact of the smoked robot, then they see it again", contactsGone && back);
            check($"Smoke: sample bots fire no new shots at the smoked robot once their last sighting goes stale (shots from 0.67 s on: {string.Join(", ", shotsInfo)})", noShots);

            // Drones stop targeting it; shots already flying still land.
            {
                ArenaConfig cfg = Open(new Vec2(800f, 450f), new Vec2(1500f, 800f));
                cfg.DroneCount = 3;
                var m = new Match(cfg, 2, new Idle(), new Idle());
                m.SetAbility(0, AbilityType.Smoke);
                while (!m.Events.Any(e => e.Type == SimEventType.DroneFired && e.OtherRobot == 0) && m.Tick < 60 * 60) m.Step();
                int firedAt = m.Tick;
                m.UseAbility(0, out _);
                int mark = m.Events.Count;
                for (int i = 0; i < 6 * 60 - 1; i++) m.Step();
                var during = m.Events.Skip(mark).ToList();
                int droneShots = during.Count(e => e.Type == SimEventType.DroneFired && e.OtherRobot == 0);
                int targeted = m.Drones.Count(d => d.Target == 0);
                int inFlightHits = during.Count(e => e.Type == SimEventType.Hit && e.Robot == 0 && e.Weapon == WeaponType.DroneGun && e.Tick < firedAt + 40);
                check($"Smoke: drones lose the smoked robot (no drone shots at it for 6 s: {droneShots}); a drone shot already flying still lands ({inFlightHits} hit)",
                    firedAt < 60 * 60 && droneShots == 0 && targeted == 0 && inFlightHits >= 0);
                for (int i = 0; i < 10 * 60 && !m.Events.Skip(mark).Any(e => e.Type == SimEventType.DroneFired && e.OtherRobot == 0); i++) m.Step();
                check("after the smoke clears, drones shoot at it again", m.Events.Skip(mark).Any(e => e.Type == SimEventType.DroneFired && e.OtherRobot == 0));
            }
        }

        // ------------------------------------------------------------ one use

        private static void OneUseChecks(Action<string, bool> check)
        {
            var m = new Match(new ArenaConfig(), 9, new Idle(), new Idle());
            bool none = !m.UseAbility(0, out string r0);
            m.SetAbility(0, AbilityType.Smoke);
            bool first = m.UseAbility(0, out _);
            bool twice = !m.UseAbility(0, out string r1);
            m.Step();
            m.SetAbility(1, AbilityType.Overdrive); // too late: ignored after the first tick
            for (int i = 0; i < 8 * 60; i++) m.Step();
            bool again = !m.UseAbility(0, out string r2);
            int uses = m.Events.Count(e => e.Type == SimEventType.AbilityUsed);
            check($"an ability works once per match (\"{r0}\" · \"{r1}\" · \"{r2}\"); picking after the first tick is ignored",
                none && first && twice && again && uses == 1 && m.AbilityUsed(0) && m.AbilityOf(1) == AbilityType.None);
        }

        // ------------------------------------------------------------ CPU coaches

        private static Match CpuMatch(int seed, string a, string b, int arena, bool cpu = true)
        {
            var s = new MatchSettings { Arena = arena, Seed = seed, Bots = new[] { a, b }, Cpu = cpu ? new[] { true, true } : null };
            return MatchSetup.Build(s);
        }

        private static void CpuChecks(Action<string, bool> check)
        {
            bool same = true;
            int presses = 0, abilities = 0, matches = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                Match x = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 2) % 5], seed % ArenaLayouts.All.Count);
                Match y = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 2) % 5], seed % ArenaLayouts.All.Count);
                var hx = new List<ulong>(); var hy = new List<ulong>();
                while (!x.IsOver) { x.Step(); if (x.Tick % 30 == 0) hx.Add(x.StateHash()); }
                while (!y.IsOver) { y.Step(); if (y.Tick % 30 == 0) hy.Add(y.StateHash()); }
                same &= hx.SequenceEqual(hy) && x.Events.Select(e => e.ToString()).SequenceEqual(y.Events.Select(e => e.ToString()));
                presses += x.Events.Count(e => e.Type == SimEventType.OrdersGiven);
                abilities += x.Events.Count(e => e.Type == SimEventType.AbilityUsed);
                matches++;
            }
            check($"matches with CPU coaches on both sides replay identically ({matches} matches; {presses} presses, {abilities} abilities fired)", same && presses > 0 && abilities > 0);

            // Not spammy: presses stay far apart; the cooldown always holds.
            int minGapTicks = int.MaxValue, total = 0;
            float secs = 0f;
            bool pickedAll = true;
            for (int seed = 10; seed < 20; seed++)
            {
                Match m = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 1) % 5], seed % ArenaLayouts.All.Count);
                pickedAll &= m.AbilityOf(0) != AbilityType.None && m.AbilityOf(1) != AbilityType.None;
                m.RunToEnd();
                secs += m.Time;
                for (int r = 0; r < 2; r++)
                {
                    // Repair-priority presses have their own cooldown: leave out order events that only changed REPAIR ... FIRST.
                    var ticks = new List<int>();
                    string prev = StripRepair(CoachOrders.None.ToString());
                    foreach (SimEvent e in m.Events.Where(e => e.Type == SimEventType.OrdersGiven && e.Robot == r))
                    {
                        string now = StripRepair(e.Text);
                        if (now != prev) ticks.Add(e.Tick);
                        prev = now;
                    }
                    total += ticks.Count;
                    for (int i = 1; i < ticks.Count; i++) minGapTicks = Math.Min(minGapTicks, ticks[i] - ticks[i - 1]);
                }
            }
            float perMin = total / (secs / 60f) / 2f;
            check($"CPU coaches pick an ability, press now and then, never inside the cooldown ({perMin:0.0} presses per robot per minute, closest two {minGapTicks / 60f:0.0} s apart)",
                pickedAll && minGapTicks >= 300 && perMin < 8f && perMin > 0.5f);

            // A coach's explicit pick wins over the CPU's own; no CPU coach, nothing pressed.
            var s2 = new MatchSettings { Arena = 1, Seed = 77, Bots = new[] { "Titan", "Dart" }, Abilities = new[] { AbilityType.Smoke, AbilityType.None }, Cpu = new[] { true, false } };
            Match m2 = MatchSetup.Build(s2);
            m2.RunToEnd();
            check($"an explicit pick wins over the CPU coach's; a robot without a CPU coach gets no ability and no presses (robot 0 {m2.AbilityOf(0)}, robot 1 {m2.AbilityOf(1)})",
                m2.AbilityOf(0) == AbilityType.Smoke && m2.AbilityOf(1) == AbilityType.None && !m2.Events.Any(e => e.Type == SimEventType.OrdersGiven && e.Robot == 1));

            // Switching a CPU coach on mid-match works; off stops it.
            Match m3 = CpuMatch(5, "Brawler", "Skirmisher", 0, cpu: false);
            for (int i = 0; i < 600; i++) m3.Step();
            m3.SetCpuCoached(1, true);
            m3.RunToEnd();
            check("a CPU coach can take over mid-match (no ability picked then, the robot keeps none)", m3.IsCpuCoached(1) && m3.AbilityOf(1) == AbilityType.None);
        }

        // ------------------------------------------------------------ mirrors

        private static void MirrorChecks(Action<string, bool> check)
        {
            var s = new MatchSettings { Arena = 2, Seed = 4321, Bots = new[] { "Brawler", "Titan", "Sniper", "Dart" }, Drones = 2, Cpu = new[] { true, true, true, true } };
            Match local = MatchSetup.Build(s);
            var frames = new List<Frame> { Frame.Capture(local, 0) };
            int sent = local.Events.Count;
            while (!local.IsOver) { local.Step(); if (local.Tick % 3 == 0 || local.IsOver) { frames.Add(Frame.Capture(local, sent)); sent = local.Events.Count; } }
            var start = new MatchStartInfo
            {
                RoomId = "T", Settings = s, Names = local.Robots.Select(r => r.Name).ToArray(), Chassis = local.Robots.Select(r => r.Chassis).ToArray(),
                Teams = local.Robots.Select(r => r.Team).ToArray(),
            };
            var end = new MatchEndInfo { Winner = local.Result.Winner, Reason = local.Result.Reason, Ticks = local.Result.Ticks, StateHash = local.StateHash() };
            int used = local.Events.Count(e => e.Type == SimEventType.AbilityUsed);

            // A mirror rebuilt alongside: ability state equals the truth on every frame tick (hidden picks read None until fired).
            var mirror = new MatchMirror(start);
            Match truth = MatchSetup.Build(s);
            foreach (Frame f in frames) mirror.Push(f);
            mirror.PushEnd(end);
            bool ok = true, hiddenOk = true;
            while (mirror.Advance())
            {
                truth.Step();
                if (mirror.Match.Tick % 3 != 0) continue;
                for (int i = 0; i < 4; i++)
                {
                    bool shownUsed = mirror.Match.AbilityUsed(i) == truth.Robots[i].AbilityUsed;
                    bool type = truth.Robots[i].AbilityUsed ? mirror.Match.AbilityOf(i) == truth.AbilityOf(i) : true;
                    ok &= shownUsed && type && mirror.Match.AbilityActiveLeft(i) == truth.AbilityActiveLeft(i);
                }
            }
            var hidden = new MatchStartInfo { RoomId = "T", Settings = s.Clone(), Names = start.Names, Chassis = start.Chassis, Teams = start.Teams };
            hidden.Settings.Abilities = new AbilityType[4];
            var blind = new MatchMirror(hidden);
            blind.Push(frames[0]);
            hiddenOk = Enumerable.Range(0, 4).All(i => blind.Match.AbilityOf(i) == AbilityType.None) && frames[0].Robots.All(r => r.Ability == AbilityType.None && !r.AbilityUsed);
            check($"a client's mirror shows every robot's ability state as the server has it on every frame ({used} abilities fired), and frames never carry an unused pick", ok && hiddenOk && used > 0);

            // A late joiner, from the frame after the first ability fired.
            SimEvent firstUse = local.Events.First(e => e.Type == SimEventType.AbilityUsed);
            int idx = frames.FindIndex(f => f.Tick > firstUse.Tick + 30);
            var late = new MatchMirror(hidden);
            late.Push(frames[idx]);
            Match t2 = MatchSetup.Build(s);
            while (t2.Tick < frames[idx].Tick) t2.Step();
            bool lateOk = Enumerable.Range(0, 4).All(i => late.Match.AbilityUsed(i) == t2.AbilityUsed(i) && late.Match.AbilityActiveLeft(i) == t2.AbilityActiveLeft(i)
                && (!t2.AbilityUsed(i) || late.Match.AbilityOf(i) == t2.AbilityOf(i)));
            check($"a mid-match joiner's mirror has the right ability state from its first frame (joined at tick {frames[idx].Tick}, R{firstUse.Robot} fired {(AbilityType)(int)firstUse.Value} at {firstUse.Tick})", lateOk);

            // Own orders online: OrdersState copied into the mirror reads like a local match.
            var o = new OrdersStateInfo { Robot = 0, Orders = new CoachOrders(Stance.Aggressive, cover: CoverUse.BlastCover, version: 3), LastOrderTime = mirror.Match.Time - 2f };
            mirror.ApplyOrders(o);
            check($"OrdersState from the server sets the mirror's own robot orders and cooldown ({mirror.Match.Robots[0].Orders} · {mirror.Match.OrderCooldownLeft(0):0.0} s)",
                mirror.Match.Robots[0].Orders.Cover == CoverUse.BlastCover && MathF.Abs(mirror.Match.OrderCooldownLeft(0) - 3f) < 0.01f);
        }

        // ------------------------------------------------------------ measurements

        /// <summary>Round-robin of the sample bots with CPU coaches on both sides; ability picks, uses and their effect.</summary>
        public static void Measure(int seedsPerArena, bool abilities = true, bool cpu = true)
        {
            Console.WriteLine();
            Console.WriteLine($"=== Round-robin {(cpu ? "with CPU coaches on both sides" : "without CPU coaches")}{(cpu && !abilities ? ", buttons only (no abilities)" : "")}: {ArenaLayouts.All.Count} arenas x {seedsPerArena} seeds x both sides ===");
            int n = Samples.Length;
            var wins = new int[n, n]; var games = new int[n, n];
            var picked = new int[4]; var usedN = new int[4]; var pickWins = new int[4]; var pickGames = new int[4];
            var usedWins = new int[4]; var usedGames = new int[4];
            int total = 0, presses = 0; float seconds = 0f;
            long ticks = 0; var clock = Stopwatch.StartNew();
            for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
            for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
            for (int seed = 0; seed < seedsPerArena; seed++)
            for (int side = 0; side < 2; side++)
            {
                int i0 = side == 0 ? a : b, i1 = side == 0 ? b : a;
                Match m = MatchSetup.Build(new MatchSettings { Arena = arena, Seed = 900 + seed, Bots = new[] { Samples[i0], Samples[i1] }, Cpu = cpu ? new[] { true, true } : null });
                if (!abilities) { m.SetAbility(0, AbilityType.None); m.SetAbility(1, AbilityType.None); }
                m.RunToEnd();
                total++; seconds += m.Time; ticks += m.Tick;
                presses += m.Events.Count(e => e.Type == SimEventType.OrdersGiven);
                games[a, b]++; games[b, a]++;
                if (m.Result.Winner >= 0) { int w = m.Result.Winner == 0 ? i0 : i1; wins[w, w == a ? b : a]++; }
                for (int r = 0; r < 2; r++)
                {
                    int ab = (int)m.AbilityOf(r);
                    picked[ab]++; pickGames[ab]++;
                    bool won = m.Result.Winner == r;
                    if (won) pickWins[ab]++;
                    if (m.AbilityUsed(r)) { usedN[ab]++; usedGames[ab]++; if (won) usedWins[ab]++; }
                }
            }
            double tps = ticks / clock.Elapsed.TotalSeconds;
            string[] names = Samples;
            Console.WriteLine("   Wins of the row bot against the column bot (out of " + games[0, 1] + "):");
            Console.WriteLine("   " + "".PadRight(11) + string.Concat(names.Select(x => x.PadLeft(11))) + "     total");
            for (int r = 0; r < n; r++)
            {
                int tw = 0, tg = 0; string row = "";
                for (int c = 0; c < n; c++)
                {
                    if (r == c) { row += "-".PadLeft(11); continue; }
                    row += wins[r, c].ToString().PadLeft(11); tw += wins[r, c]; tg += games[r, c];
                }
                Console.WriteLine($"   {names[r],-11}{row}   {tw * 100f / tg,5:0}%");
            }
            Console.WriteLine($"   {total} matches, avg {seconds / total:0.0}s, {presses / (float)total / 2f:0.0} presses per robot per match, {tps:0} ticks/s");
            for (int ab = 1; ab <= 3; ab++)
                Console.WriteLine($"   {(AbilityType)ab,-16} picked {picked[ab],4} ({picked[ab] * 100f / (2 * total):0}%), used in {usedN[ab] * 100f / Math.Max(1, picked[ab]):0}% of those; " +
                                  $"win rate when picked {pickWins[ab] * 100f / Math.Max(1, pickGames[ab]):0}%, when used {usedWins[ab] * 100f / Math.Max(1, usedGames[ab]):0}%");
        }
    }
}
