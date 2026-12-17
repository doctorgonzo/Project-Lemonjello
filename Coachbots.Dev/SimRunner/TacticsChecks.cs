using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Player decisions (designer 2026-12-16), in the simulation: energy routing, repair priority, mines, the called drone,
    /// the zone, the CPU coach using them, determinism, and the client's mirror (hidden mines per viewer). NetChecks.Tactics.cs
    /// does the same through the real server.
    /// </summary>
    public static class TacticsChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== player decisions: energy, repair priority, mines, drone, zone");
            EnergyChecks(check);
            RepairChecks(check);
            MineChecks(check);
            DroneChecks(check);
            ZoneChecks(check);
            ZoneBotChecks(check);
            CpuChecks(check);
            MirrorChecks(check);
            SandboxCheck(check);
        }

        private sealed class Idle : IBot
        {
            public ISensors Last;
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c) { Last = s; }
        }

        /// <summary>Drives straight at a fixed throttle; optionally holds both triggers.</summary>
        private sealed class Driver : IBot
        {
            public float Throttle = 1f;
            public bool Fire;
            public ISensors Last;
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors s, IControls c)
            {
                Last = s;
                c.Throttle = Throttle; c.Turn = 0f; c.TurretTurn = 0f; c.RadarTurn = 1f;
                c.FireMainGun = Fire; c.FireMachineGun = Fire;
            }
        }

        private static ArenaConfig Open(Vec2 r0, Vec2 r1, bool zone = false)
        {
            var c = new ArenaConfig { CustomSpawns = true, Spawn0X = r0.X, Spawn0Y = r0.Y, Spawn0Heading = 0f, Spawn1X = r1.X, Spawn1Y = r1.Y, Spawn1Heading = 0f };
            c.Cover = new List<CoverSpec>();
            c.ZoneEnabled = zone;
            return c;
        }

        private static readonly string[] Samples = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };
        private static bool Near(float a, float b, float tol = 0.01f) => MathF.Abs(a - b) <= tol;

        // ------------------------------------------------------------ energy routing

        private static void EnergyChecks(Action<string, bool> check)
        {
            float Speed(EnergyMode mode, bool overdrive = false)
            {
                var m = new Match(Open(new Vec2(200f, 450f), new Vec2(1400f, 800f)), 1, new Driver(), new Idle());
                if (overdrive) { m.SetAbility(0, AbilityType.Overdrive); m.UseAbility(0, out _); }
                m.PressButton(0, OrderButtons.EnergyButton(mode), out _);
                for (int i = 0; i < 120; i++) m.Step();
                return m.Robots[0].Speed;
            }
            float Reload(EnergyMode mode)
            {
                var m = new Match(Open(new Vec2(200f, 450f), new Vec2(1400f, 800f)), 1, new Driver { Throttle = 0f, Fire = true }, new Idle());
                m.PressButton(0, OrderButtons.EnergyButton(mode), out _);
                m.Step();
                return m.Robots[0].MainGunCooldown;
            }
            float se = Speed(EnergyMode.Even), sg = Speed(EnergyMode.Guns), sn = Speed(EnergyMode.Engine), sa = Speed(EnergyMode.Armor), sod = Speed(EnergyMode.Engine, true);
            check($"energy routing, speed: EVEN {se:0} · ENGINE {sn:0} (+30%) · GUNS {sg:0} and ARMOR {sa:0} (-15%) · ENGINE with Overdrive {sod:0.0} (1.3 x 1.6: they multiply)",
                Near(se, 120f) && Near(sn, 156f) && Near(sg, 102f) && Near(sa, 102f) && Near(sod, 249.6f, 0.05f));
            float re = Reload(EnergyMode.Even), rg = Reload(EnergyMode.Guns), rn = Reload(EnergyMode.Engine), ra = Reload(EnergyMode.Armor);
            check($"energy routing, fire rate: main-gun reload EVEN {re:0.000} s · GUNS {rg:0.000} s (+30% rate) · ENGINE {rn:0.000} s and ARMOR {ra:0.000} s (-15%)",
                Near(re, 1.6f, 1e-4f) && Near(rg, 1.6f / 1.3f, 1e-4f) && Near(rn, 1.6f / 0.85f, 1e-4f) && Near(ra, 1.6f / 0.85f, 1e-4f));

            // Damage taken, through a mine under the robot (40 tread damage, no armor).
            float MineDamage(EnergyMode mode)
            {
                var m = new Match(Open(new Vec2(200f, 450f), new Vec2(900f, 450f)), 1, new Idle(), new Idle());
                m.PressButton(1, OrderButtons.EnergyButton(mode), out _);
                m.Step();
                m.MirrorMines.Add(new Mine { Id = 99, Owner = 0, Team = 0, Position = m.Robots[1].Position + new Vec2(0f, 10f), Armed = true });
                m.Step();
                return m.Events.Where(e => e.Type == SimEventType.Hit && e.Weapon == WeaponType.Mine).Sum(e => e.Value);
            }
            float de = MineDamage(EnergyMode.Even), dg = MineDamage(EnergyMode.Guns), dn = MineDamage(EnergyMode.Engine), da = MineDamage(EnergyMode.Armor);
            check($"energy routing, damage taken (a 40-damage mine): EVEN {de:0.0} · ARMOR {da:0.0} (-25%) · GUNS {dg:0.0} and ENGINE {dn:0.0} (+15%)",
                Near(de, 40f) && Near(da, 30f) && Near(dg, 46f) && Near(dn, 46f));

            // Its own 8 s cooldown, independent of the order cooldown both ways.
            var m2 = new Match(Open(new Vec2(200f, 450f), new Vec2(1400f, 800f)), 2, new Idle(), new Idle());
            bool p1 = m2.PressButton(0, OrderButton.EnergyGuns, out _);
            bool orderOk = m2.PressButton(0, OrderButton.Aggressive, out _);
            bool again = !m2.PressButton(0, OrderButton.EnergyArmor, out float w1);
            string why = m2.LastRefusal(0);
            float cd = m2.EnergyCooldownLeft(0);
            m2.Step();
            EnergyMode afterStep = m2.Robots[0].EnergyMode;
            while (m2.Time < 7.9f) m2.Step();
            bool stillRefused = !m2.PressButton(0, OrderButton.EnergyArmor, out _);
            bool orderAgain = m2.PressButton(0, OrderButton.Timid, out _); // order cooldown long over
            while (m2.Time < 8.01f) m2.Step();
            bool okAfter = m2.PressButton(0, OrderButton.EnergyArmor, out _);
            m2.Step();
            bool energyAfterOrder = m2.PressButton(1, OrderButton.Aggressive, out _) && m2.PressButton(1, OrderButton.EnergyEngine, out _);
            int changes = m2.Events.Count(e => e.Type == SimEventType.EnergyModeChanged && e.Robot == 0);
            check($"energy routing has its own {m2.Config.EnergyCooldownSeconds:0} s cooldown, separate from the order cooldown both ways (second switch refused, wait {w1:0.0} s, \"{why}\"; order presses go through meanwhile; switch effective next tick: {afterStep}; {changes} EnergyModeChanged events)",
                p1 && orderOk && again && Near(w1, 8f) && Near(cd, 8f) && why.Contains("energy") && afterStep == EnergyMode.Guns && stillRefused && orderAgain && okAfter
                && m2.Robots[0].EnergyMode == EnergyMode.Armor && energyAfterOrder && changes == 2 && m2.Robots[0].Orders.Stance == Stance.Cautious);
            check("sensors report the robot's own energy routing", ((Idle)null) == null && SensorsEnergy() == EnergyMode.Engine);
        }

        private static EnergyMode SensorsEnergy()
        {
            var bot = new Idle();
            var m = new Match(Open(new Vec2(200f, 450f), new Vec2(1400f, 800f)), 3, bot, new Idle());
            m.PressButton(0, OrderButton.EnergyEngine, out _);
            m.Step();
            return bot.Last.EnergyMode;
        }

        // ------------------------------------------------------------ repair priority

        private static void RepairChecks(Action<string, bool> check)
        {
            // Its own cooldown.
            var m = new Match(Open(new Vec2(200f, 450f), new Vec2(1400f, 800f)), 4, new Idle(), new Idle());
            bool a = m.PressButton(0, OrderButton.Aggressive, out _);
            bool b = m.PressButton(0, OrderButton.RepairTreads, out _);
            bool c2 = !m.PressButton(0, OrderButton.RepairHull, out float w);
            string why = m.LastRefusal(0);
            m.Step();
            CoachOrders o = m.Robots[0].Orders;
            check($"repair priority has its own {m.Config.RepairOrderCooldownSeconds:0} s cooldown (pressed right after an order; a second press waits {w:0.0} s, \"{why}\"); it sets Orders.RepairFirst and keeps the rest ({o})",
                a && b && c2 && Near(w, 5f) && why.Contains("repair") && o.RepairFirst == RepairPriority.Treads && o.Stance == Stance.Aggressive && Near(m.RepairCooldownLeft(0), 5f - m.Config.Dt, 1e-3f));

            // Sample bots repair the ordered group first.
            var firsts = new List<string>();
            bool all = true;
            foreach (string name in Samples)
                foreach (bool ordered in new[] { false, true })
                {
                    // The enemy beyond radar range: the Dart only repairs out of the fight.
                    var mm = new Match(Open(new Vec2(100f, 800f), new Vec2(1500f, 100f)), 5, MatchSetup.MakeSample(name), new Idle());
                    Robot r = mm.Robots[0];
                    r.Energy = 100f;
                    r.Part(PartId.TreadLeft).Health = r.Part(PartId.TreadLeft).MaxHealth * 0.25f;
                    r.Part(PartId.FrontHull).Health = r.Part(PartId.FrontHull).MaxHealth * 0.2f;
                    if (r.Loadout.HasMainGun) r.Part(PartId.MainGun).Health = r.Part(PartId.MainGun).MaxHealth * 0.22f;
                    if (ordered) mm.PressButton(0, OrderButton.RepairTreads, out _);
                    PartId? first = null;
                    for (int i = 0; i < 6 * 60 && first == null; i++)
                    {
                        mm.Step();
                        SimEvent e = mm.Events.FirstOrDefault(x => x.Type == SimEventType.RepairStarted && x.Robot == 0);
                        if (e != null) first = e.Part;
                    }
                    if (ordered)
                    {
                        firsts.Add($"{name} {first?.ToString() ?? "none"}");
                        all &= first == PartId.TreadLeft;
                    }
                }
            check($"under REPAIR TREADS every sample bot repairs its tread first, ahead of a worse hull and gun ({string.Join(", ", firsts)})", all);
        }

        // ------------------------------------------------------------ mines

        private static void MineChecks(Action<string, bool> check)
        {
            // Robot 0 drops a mine and drives on east; robot 1 follows the same line and runs over it.
            var owner = new Driver();
            var victim = new Driver();
            var cfg = Open(new Vec2(800f, 450f), new Vec2(250f, 450f));
            var m = new Match(cfg, 6, owner, victim);
            int dropTick = m.Tick;
            bool dropped = m.PressButton(0, OrderButton.DropMine, out _);
            bool twice = !m.PressButton(0, OrderButton.DropMine, out _);
            string twiceWhy = m.LastRefusal(0);
            int leftAfterPress = m.MinesLeft(0);
            m.Step();
            Mine mine = m.Mines.FirstOrDefault();
            Vec2 at = mine?.Position ?? Vec2.Zero;
            bool behind = mine != null && Near(at.X, 800f - cfg.MineDropDistance, 0.5f) && Near(at.Y, 450f, 0.5f);
            bool armedEarly = false, armedOnTime = false;
            float revealDist = -1f, triggerDist = -1f;
            bool ownerAlwaysKnows = true, hiddenBefore = true;
            int triggerTick = -1;
            float slowSpeed = 0f, freeSpeed = 0f;
            PartId hitPart = PartId.Radar;
            float treadBefore = m.Robots[1].Part(PartId.TreadLeft).Health, treadDamage = 0f;
            while (m.Tick < 12 * 60 && !m.IsOver)
            {
                m.Step();
                int t = m.Tick;
                if (t - 1 - dropTick == cfg.MineArmSeconds * 60 - 1 && m.Mines.Count > 0) armedEarly = m.Mines[0].Armed;
                if (t - 1 - dropTick == cfg.MineArmSeconds * 60 && m.Mines.Count > 0) armedOnTime = m.Mines[0].Armed;
                if (triggerTick < 0)
                {
                    float d = Vec2.Distance(m.Robots[1].Position, at);
                    bool sees = victim.Last.Mines.Any(x => !x.Own);
                    if (sees && revealDist < 0f) revealDist = d;
                    if (!sees && revealDist < 0f && d <= cfg.MineRevealRange - 3f) hiddenBefore = false;
                    if (revealDist >= 0f && !sees && m.Mines.Count > 0) hiddenBefore = false; // once known, stays known
                    if (m.Mines.Count > 0) ownerAlwaysKnows &= owner.Last.Mines.Count == 1 && owner.Last.Mines[0].Own;
                    SimEvent trig = m.Events.LastOrDefault(e => e.Type == SimEventType.MineTriggered);
                    if (trig != null)
                    {
                        triggerTick = trig.Tick; triggerDist = d; hitPart = trig.Part;
                        treadDamage = treadBefore - m.Robots[1].Part(PartId.TreadLeft).Health;
                    }
                }
                else
                {
                    if (t - triggerTick == 150) slowSpeed = m.Robots[1].Speed;
                    if (t - triggerTick == 210) freeSpeed = m.Robots[1].Speed;
                }
            }
            check($"DROP MINE puts a mine {cfg.MineDropDistance:0} units behind the robot at the next tick; one at a time (\"{twiceWhy}\"); MinesLeft counts it at once ({leftAfterPress})",
                dropped && twice && twiceWhy.Contains("already") && leftAfterPress == 2 && behind && m.Events.Any(e => e.Type == SimEventType.MineDropped && e.Robot == 0));
            check($"a mine arms after {cfg.MineArmSeconds:0} s (armed a tick early: {armedEarly}, on time: {armedOnTime})", !armedEarly && armedOnTime);
            check($"an enemy mine is hidden from the enemy's sensors until it comes within {cfg.MineRevealRange:0} units (seen at {revealDist:0.0}), then stays known; its owner always knows it",
                hiddenBefore && revealDist <= cfg.MineRevealRange && revealDist > cfg.MineRevealRange - 3f && ownerAlwaysKnows);
            float ratio = freeSpeed > 0f ? slowSpeed / freeSpeed : 0f;
            check($"an armed mine goes off under the enemy (centre {triggerDist:0.0} units away): {treadDamage:0} damage to its {hitPart} (of {m.Robots[1].Part(PartId.TreadLeft).MaxHealth:0}) and {cfg.MineSlowSeconds:0} s at half speed ({slowSpeed:0.0} vs {freeSpeed:0.0} after, x{ratio:0.00}); the mine is gone",
                triggerTick > 0 && triggerDist <= cfg.MineTriggerRadius && Near(treadDamage, 40f) && hitPart == PartId.TreadLeft && ratio > 0.45f && ratio < 0.55f && m.Mines.Count == 0
                && m.Robots[1].SlowTicksLeft == 0);

            // Three per round; own robots, unarmed mines and drones don't set one off.
            var m2 = new Match(Open(new Vec2(800f, 450f), new Vec2(250f, 450f)), 7, new Driver(), new Idle());
            int ok = 0;
            for (int i = 0; i < 4; i++) { if (m2.PressButton(0, OrderButton.DropMine, out _)) ok++; for (int k = 0; k < 30; k++) m2.Step(); }
            string none = m2.LastRefusal(0);
            check($"{m2.Config.MinesPerRound} mines per round (4 presses: {ok} dropped, then \"{none}\"; MinesLeft {m2.MinesLeft(0)})", ok == 3 && none.Contains("no mines") && m2.MinesLeft(0) == 0 && m2.Mines.Count == 3);

            var cfg3 = Open(new Vec2(800f, 450f), new Vec2(250f, 700f));
            cfg3.DroneCount = 1;
            var m3 = new Match(cfg3, 8, new Idle(), new Idle());
            m3.PressButton(0, OrderButton.DropMine, out _);
            m3.Step();
            Vec2 spot = m3.Mines[0].Position;
            bool unarmedSafe = true, ownSafe = true, droneSafe = true;
            for (int i = 0; i < 50; i++) { m3.Robots[1].Position = spot; m3.Step(); unarmedSafe &= m3.Mines.Count == 1; }
            m3.Robots[1].Position = new Vec2(250f, 700f);
            for (int i = 0; i < 60; i++) { m3.Robots[0].Position = spot; m3.Step(); ownSafe &= m3.Mines.Count == 1; }
            m3.Robots[0].Position = new Vec2(1400f, 150f);
            for (int i = 0; i < 60; i++) { m3.MirrorDrones[0].Position = spot; m3.Step(); droneSafe &= m3.Mines.Count == 1; }
            bool armed = m3.Mines.Count == 1 && m3.Mines[0].Armed;
            m3.Robots[1].Position = spot;
            m3.Step();
            check($"an unarmed mine, its own robot and a drone over it don't set it off; then the enemy does (armed {armed}, gone {m3.Mines.Count == 0})",
                unarmedSafe && ownSafe && droneSafe && armed && m3.Mines.Count == 0 && m3.Events.Any(e => e.Type == SimEventType.MineTriggered && e.Robot == 1));
            // The after-match summary used to crash on a mine hit (it counted 4 weapons, mines are the 5th).
            string why = null;
            try { foreach (int who in new[] { 0, 1 }) if (string.IsNullOrEmpty(MatchSummary.Build(m3, who, "Test"))) why = "empty summary"; }
            catch (Exception e) { why = e.GetType().Name; }
            check($"the after-match summary builds for both robots after a mine hit{(why != null ? " (" + why + ")" : "")}",
                why == null && m3.Events.Any(e => e.Type == SimEventType.Hit && e.Weapon == WeaponType.Mine));
        }

        // ------------------------------------------------------------ the called drone

        private static void DroneChecks(Action<string, bool> check)
        {
            // 2v2: robots 0 and 2 against 1 and 3, one hostile drone. Robot 0 fires east all the time.
            var cfg = new ArenaConfig { TeamMode = true, DroneCount = 1, ZoneEnabled = false };
            cfg.Cover = new List<CoverSpec>();
            Vec2[] pos = { new Vec2(600f, 450f), new Vec2(900f, 450f), new Vec2(600f, 620f), new Vec2(900f, 620f) };
            Match Make2v2()
            {
                var mt = new Match(cfg, 9, new IBot[] { new Driver { Throttle = 0f, Fire = true }, new Idle(), new Idle(), new Idle() });
                for (int i = 0; i < 4; i++) { mt.Robots[i].Position = pos[i]; mt.Robots[i].Heading = i % 2 == 0 ? 0f : 180f; }
                return mt;
            }
            Match twin = Make2v2();
            twin.Robots[2].Energy = 20f;
            twin.Step();
            var m = Make2v2();
            m.Robots[2].Energy = 20f;
            bool poor = !m.PressButton(2, OrderButton.CallDrone, out _);
            string poorWhy = m.LastRefusal(2);
            float e0 = m.Robots[0].Energy;
            bool called = m.PressButton(0, OrderButton.CallDrone, out _);
            bool again = !m.PressButton(0, OrderButton.CallDrone, out _);
            string againWhy = m.LastRefusal(0);
            int callTick = m.Tick;
            m.Step();
            Drone d = m.Drones.FirstOrDefault(x => x.Called);
            float startGap = d == null ? -1f : Vec2.Distance(d.Position, pos[0]);
            float spent = twin.Robots[0].Energy - m.Robots[0].Energy; // against the same tick without the call (the gun spends energy too)
            bool expired = false;
            int expireTick = -1;
            while (!m.IsOver && m.Tick < callTick + 20 * 60)
            {
                m.Step();
                SimEvent ex = m.Events.FirstOrDefault(x => x.Type == SimEventType.DroneExpired);
                if (ex != null && expireTick < 0) { expireTick = ex.Tick; expired = !m.Drones.Any(x => x.Called); }
            }
            int id = Match.CalledDroneIdBase;
            var fired = m.Events.Where(e => e.Type == SimEventType.DroneFired && (int)e.Value == id).ToList();
            var hits = m.Events.Where(e => e.Type == SimEventType.Hit && e.Weapon == WeaponType.DroneGun && e.OtherRobot == 0).ToList();
            var droneHits = m.Events.Where(e => e.Type == SimEventType.DroneHit && e.Robot == 0 && e.Weapon == WeaponType.DroneGun).ToList();
            bool enemiesOnly = fired.All(e => e.OtherRobot == -1 || e.OtherRobot == 1 || e.OtherRobot == 3) && hits.All(e => e.Robot == 1 || e.Robot == 3);
            bool ownShotsPass = !m.Events.Any(e => e.Type == SimEventType.DroneHit && (int)e.Value2 == id && (e.Robot == 0 || e.Robot == 2));
            check($"CALL DRONE costs {cfg.CallDroneEnergy:0} energy (spent {spent:0}), is refused without it (\"{poorWhy}\") and works once per round (\"{againWhy}\"); the drone appears next to its robot owned by it (drone {(d == null ? "missing" : $"owner {d.Owner} team {d.Team} {startGap:0} units away")}, called {m.DroneCalled(0)})",
                poor && poorWhy.Contains("energy") && called && again && againWhy.Contains("already") && Near(spent, 30f, 0.5f) && d != null && d.Owner == 0 && d.Team == 0
                && startGap < 80f && m.Events.Any(e => e.Type == SimEventType.DroneCalled && e.Robot == 0) && m.DroneCalled(0));
            check($"the called drone leaves after {cfg.CalledDroneSeconds:0} s (DroneExpired {(expireTick - callTick) / 60f:0.00} s after the press)", expired && expireTick - callTick == 15 * 60);
            check($"the called drone attacks only enemies: {fired.Count} shots, {hits.Count} hits on robots (all on the other team), {droneHits.Count} hits on drones; no friendly fire, and its own team's shots pass through it",
                fired.Count > 5 && enemiesOnly && hits.Count > 0 && ownShotsPass);

            // With the enemy robot far off, it goes for the hostile drone.
            var cfg2 = Open(new Vec2(500f, 450f), new Vec2(1500f, 850f));
            cfg2.DroneCount = 1;
            var m2 = new Match(cfg2, 10, new Idle(), new Idle());
            m2.MirrorDrones[0].Position = new Vec2(700f, 300f);
            m2.PressButton(0, OrderButton.CallDrone, out _);
            bool hitDrone = false;
            for (int i = 0; i < 8 * 60 && !hitDrone; i++)
            {
                m2.Step();
                hitDrone = m2.Events.Any(e => e.Type == SimEventType.DroneHit && (int)e.Value2 == 0 && e.Weapon == WeaponType.DroneGun);
            }
            var sensed = ((Idle)null) == null ? SensedFriendly() : false;
            check($"the called drone also attacks enemy drones (hostile drone hit: {hitDrone}); its own team's sensors list it as Friendly wherever it is ({sensed})", hitDrone && sensed);
        }

        private static bool SensedFriendly()
        {
            var bot = new Idle();
            var m = new Match(Open(new Vec2(500f, 450f), new Vec2(1500f, 850f)), 11, bot, new Idle());
            m.PressButton(0, OrderButton.CallDrone, out _);
            m.Step(); m.Step();
            return bot.Last.Drones.Count == 1 && bot.Last.Drones[0].Friendly && bot.Last.Drones[0].Owner == 0 && bot.Last.Drones[0].Id == Match.CalledDroneIdBase;
        }

        // ------------------------------------------------------------ the zone

        private static Match IdleZoneMatch(int seed, int robots = 2, bool teams = false, int arena = -1)
        {
            ArenaConfig cfg = arena >= 0 ? MatchSetup.Config(new MatchSettings { Arena = arena, Bots = new string[robots] }) : new ArenaConfig();
            cfg.TeamMode = teams;
            var bots = Enumerable.Range(0, robots).Select(_ => (IBot)new Idle()).ToArray();
            return new Match(cfg, seed, bots);
        }

        private static void ZoneChecks(Action<string, bool> check)
        {
            // Appears at 30%, moves every 5 s, same spots from the same seed.
            Match a = IdleZoneMatch(21), b = IdleZoneMatch(21), c = IdleZoneMatch(22);
            a.RunToEnd(); b.RunToEnd(); c.RunToEnd();
            var za = a.Events.Where(e => e.Type == SimEventType.ZoneAppeared || e.Type == SimEventType.ZoneMoved).ToList();
            var zb = b.Events.Where(e => e.Type == SimEventType.ZoneAppeared || e.Type == SimEventType.ZoneMoved).ToList();
            var zc = c.Events.Where(e => e.Type == SimEventType.ZoneAppeared || e.Type == SimEventType.ZoneMoved).ToList();
            int appear = (int)MathF.Round(a.Config.MaxTicks * 0.3f);
            bool timing = za.Count > 2 && za[0].Type == SimEventType.ZoneAppeared && za[0].Tick == appear && za.Skip(1).Select((e, i) => e.Tick == appear + 300 * (i + 1)).All(x => x);
            bool same = za.Select(e => e.Position).SequenceEqual(zb.Select(e => e.Position));
            bool differs = !za.Select(e => e.Position).SequenceEqual(zc.Select(e => e.Position));
            float minJump = za.Zip(za.Skip(1), (x, y) => Vec2.Distance(x.Position, y.Position)).Min();
            check($"the zone appears at 30% of the match timer (tick {za.FirstOrDefault()?.Tick}, {appear * a.Config.Dt:0} s) and jumps every 5 s ({za.Count - 1} moves, shortest jump {minJump:0} units); same seed, same spots; another seed, other spots",
                timing && same && differs && a.Zone != null && Near(a.Zone.Radius, 90f));

            // Spots: never on cover, inside the walls, reachable; every arena, many spots.
            int spots = 0, bad = 0;
            for (int arena = 0; arena < ArenaLayouts.All.Count; arena++)
                for (int seed = 1; seed <= 3; seed++)
                {
                    Match m = IdleZoneMatch(seed * 17 + arena, 2, false, arena);
                    float rad = m.Config.ZoneRadius, wall = rad + m.Config.CollisionRadius - 0.5f;
                    bool[] reach = m.ReachableCells(out int cols, out int rows, out float cell);
                    Vec2? prev = null;
                    for (int i = 0; i < 25; i++)
                    {
                        Vec2 p = m.PickZoneSpot(prev);
                        prev = p;
                        spots++;
                        int cx = (int)(p.X / cell), cy = (int)(p.Y / cell);
                        bool okSpot = !m.CoverField.Near(p, rad) && p.X >= wall && p.Y >= wall && p.X <= m.Config.ArenaWidth - wall && p.Y <= m.Config.ArenaHeight - wall
                            && reach[cy * cols + cx];
                        // The circle itself clear of every chunk.
                        foreach (CoverChunk k in m.CoverChunks)
                        {
                            float nx = ArenaMath.Clamp(p.X, k.Rect.MinX, k.Rect.MaxX), ny = ArenaMath.Clamp(p.Y, k.Rect.MinY, k.Rect.MaxY);
                            if (Vec2.Distance(p, new Vec2(nx, ny)) < rad) okSpot = false;
                        }
                        if (!okSpot) bad++;
                    }
                }
            check($"zone spots never overlap cover, stay clear of the walls and are reachable ({spots} spots over {ArenaLayouts.All.Count} arenas, {bad} bad)", bad == 0 && spots > 100);

            // Contested: nobody gains.
            // The zone kept still here, so the robots stay inside it.
            var still = new ArenaConfig { ZoneMoveSeconds = 1000f };
            var k1 = new Match(still, 23, new Idle(), new Idle());
            while (k1.Zone == null) k1.Step();
            float e0 = k1.Robots[0].Energy, e1 = k1.Robots[1].Energy;
            for (int i = 0; i < 5 * 60; i++)
            {
                k1.Robots[0].Position = k1.Zone.Center + new Vec2(-25f, 0f);
                k1.Robots[1].Position = k1.Zone.Center + new Vec2(25f, 0f);
                k1.Step();
            }
            check($"two enemies in the zone contest it: no hold, no energy (hold {k1.ZoneHold(0):0.0}/{k1.ZoneHold(1):0.0} s, energy {e0:0}→{k1.Robots[0].Energy:0}, {e1:0}→{k1.Robots[1].Energy:0}, holder {k1.ZoneHolder}, contested {k1.ZoneContested})",
                k1.ZoneHold(0) == 0f && k1.ZoneHold(1) == 0f && k1.Robots[0].Energy == e0 && k1.Robots[1].Energy == e1 && k1.ZoneHolder == -1 && k1.ZoneContested);

            // Alone: energy, repair and hold; 15 s in total wins, progress kept while away.
            var bot0 = new Idle();
            var cfgW = new ArenaConfig { ZoneMoveSeconds = 1000f };
            var w = new Match(cfgW, 24, bot0, new Idle());
            w.Robots[0].Part(PartId.FrontHull).Health = 60f;
            w.Robots[0].Energy = 10f;
            while (w.Zone == null) w.Step();
            int t0 = w.Tick;
            void Hold(int ticks) { for (int i = 0; i < ticks && !w.IsOver; i++) { w.Robots[0].Position = w.Zone.Center; w.Step(); } }
            void Away(int ticks) { for (int i = 0; i < ticks && !w.IsOver; i++) { w.Robots[0].Position = new Vec2(60f, 60f); w.Step(); } }
            Hold(5 * 60);
            float energy5 = w.Robots[0].Energy, hull5 = w.Robots[0].Part(PartId.FrontHull).Health, hold5 = w.ZoneHold(0);
            ZoneInfo zi = bot0.Last.Zone;
            Hold(3 * 60);
            Away(4 * 60);
            float holdAway = w.ZoneHold(0);
            bool notOverYet = !w.IsOver;
            Hold(7 * 60 - 1);
            bool stillOn = !w.IsOver;
            Hold(1);
            check($"alone in the zone: +{energy5 - 10f:0.0} energy and +{hull5 - 60f:0.0} hull health in 5 s ({cfgW.ZoneEnergyPerSecond:0}/s, {cfgW.ZoneRepairPerSecond:0}/s), hold {hold5:0.00} s; sensors agree (held by you {zi.HeldByYou}, own hold {zi.OwnHold:0.0} s)",
                Near(energy5 - 10f, 20f, 0.05f) && Near(hull5 - 60f, 10f, 0.05f) && Near(hold5, 5f, 0.02f) && zi.Active && zi.HeldByYou && Near(zi.OwnHold, hold5, 0.02f) && zi.Center.Equals(w.Zone.Center));
            check($"holding it 15 s in total wins the round, progress kept while away (hold {holdAway:0.0} s after leaving; {w.Result?.Reason} at {(w.Tick - t0) / 60f:0.00} s after it appeared; ByZone {w.Result?.ByZone})",
                Near(holdAway, 8f, 0.02f) && notOverYet && stillOn && w.IsOver && w.Result.Winner == 0 && w.Result.ByZone && w.Result.Reason.Contains("held the zone")
                && w.Tick - t0 == 19 * 60 && w.Events.Last().Type == SimEventType.MatchEnded);

            // Team hold: two teammates hold it together.
            var t = IdleZoneMatch(25, 4, true);
            while (t.Zone == null) t.Step();
            float e2 = t.Robots[2].Energy;
            for (int i = 0; i < 3 * 60; i++)
            {
                t.Robots[0].Position = t.Zone.Center + new Vec2(-31f, 0f);
                t.Robots[2].Position = t.Zone.Center + new Vec2(31f, 0f);
                t.Step();
            }
            check($"in 2v2 the hold time is the team's: two teammates hold it together (team 0 {t.ZoneHold(0):0.0} s, team 1 {t.ZoneHold(1):0.0} s, holder {t.ZoneHolder}; robot 2's energy {e2:0}→{t.Robots[2].Energy:0})",
                Near(t.ZoneHold(0), 3f, 0.02f) && t.ZoneHold(1) == 0f && t.ZoneHolder == 0 && t.Robots[2].Energy > e2 + 11f);
        }

        /// <summary>Sample bots under ZONE: CONTEST go and stand in the zone; under IGNORE they stay out of it.</summary>
        private static void ZoneBotChecks(Action<string, bool> check)
        {
            var lines = new List<string>();
            bool all = true;
            foreach (string name in Samples)
            {
                float Fraction(OrderButton b)
                {
                    var m = new Match(new ArenaConfig { ZoneAppearFraction = 0.05f }, 31, MatchSetup.MakeSample(name), new Idle());
                    m.Robots[1].Position = new Vec2(m.Config.ArenaWidth - 80f, 80f);
                    void Heal() { foreach (PartState p in m.Robots[1].Parts) p.Health = p.MaxHealth; }
                    m.PressButton(0, b, out _);
                    while (m.Zone == null && !m.IsOver) { Heal(); m.Step(); }
                    int inside = 0, ticks = 0;
                    for (int i = 0; i < 25 * 60 && !m.IsOver; i++)
                    {
                        Heal();
                        m.Step();
                        if (i < 8 * 60) continue;
                        ticks++;
                        if (m.Zone.Contains(m.Robots[0].Position)) inside++;
                    }
                    return ticks == 0 ? (m.Result?.ByZone == true ? 1f : 0f) : inside / (float)ticks;
                }
                float contest = Fraction(OrderButton.ZoneContest), ignore = Fraction(OrderButton.ZoneIgnore);
                lines.Add($"{name} {contest * 100f:0}%/{ignore * 100f:0}%");
                all &= contest >= 0.4f && contest >= ignore + 0.3f; // under IGNORE a bot may still cross it on its way
            }
            check($"sample bots under CONTEST go and stand in the zone (it jumps every 5 s), under IGNORE don't go for it (time inside, contest/ignore: {string.Join(", ", lines)})", all);
        }

        // ------------------------------------------------------------ CPU coach

        private static Match CpuMatch(int seed, string a, string b, int arena, int robots = 2, bool teams = false, int drones = 0)
        {
            var bots = robots == 2 ? new[] { a, b } : new[] { a, b, Samples[(seed + 3) % 5], Samples[(seed + 4) % 5] };
            var s = new MatchSettings { Arena = arena, Seed = seed, Bots = bots, Teams = teams, Drones = drones, Cpu = Enumerable.Repeat(true, bots.Length).ToArray() };
            return MatchSetup.Build(s);
        }

        private static void CpuChecks(Action<string, bool> check)
        {
            var modes = new HashSet<EnergyMode>();
            int repairs = 0, mines = 0, drones = 0, contest = 0, ignore = 0, matches = 0;
            int energyFast = 0, mineFast = 0;
            for (int seed = 40; seed < 56; seed++)
            {
                Match m = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 2) % 5], seed % ArenaLayouts.All.Count, seed % 4 == 0 ? 4 : 2, seed % 8 == 0);
                m.RunToEnd();
                matches++;
                foreach (SimEvent e in m.Events.Where(e => e.Type == SimEventType.EnergyModeChanged)) modes.Add((EnergyMode)(int)e.Value);
                mines += m.Events.Count(e => e.Type == SimEventType.MineDropped);
                drones += m.Events.Count(e => e.Type == SimEventType.DroneCalled);
                for (int r = 0; r < m.Robots.Count; r++)
                {
                    string prev = CoachOrders.None.ToString();
                    foreach (SimEvent e in m.Events.Where(e => e.Type == SimEventType.OrdersGiven && e.Robot == r))
                    {
                        if (e.Text.Contains("REPAIR ") && e.Text != prev && AbilityChecks.StripRepair(e.Text) == AbilityChecks.StripRepair(prev)) repairs++;
                        if (e.Text.Contains("CONTEST ZONE") && !prev.Contains("CONTEST ZONE")) contest++;
                        if (e.Text.Contains("IGNORE ZONE") && !prev.Contains("IGNORE ZONE")) ignore++;
                        prev = e.Text;
                    }
                    var et = m.Events.Where(e => e.Type == SimEventType.EnergyModeChanged && e.Robot == r).Select(e => e.Tick).ToList();
                    for (int i = 1; i < et.Count; i++) if (et[i] - et[i - 1] < 8 * 60) energyFast++;
                    var mt = m.Events.Where(e => e.Type == SimEventType.MineDropped && e.Robot == r).Select(e => e.Tick).ToList();
                    for (int i = 1; i < mt.Count; i++) if (mt[i] - mt[i - 1] < 4 * 60) mineFast++;
                }
            }
            check($"over {matches} CPU-coached matches the CPU coach uses every decision: energy routings {string.Join("/", modes.OrderBy(x => x))}, {repairs} repair-priority presses, {mines} mines, {drones} drones called, ZONE CONTEST {contest}, IGNORE {ignore}",
                modes.Contains(EnergyMode.Guns) && modes.Contains(EnergyMode.Engine) && modes.Contains(EnergyMode.Armor) && modes.Contains(EnergyMode.Even)
                && repairs > 0 && mines > 0 && drones > 0 && contest > 0 && ignore > 0);
            check($"the CPU coach isn't spammy: energy switches at least 8 s apart, mines at least 4 s apart ({energyFast} and {mineFast} too close)", energyFast == 0 && mineFast == 0);

            // Determinism with all of it going on (2v2 with drones included).
            bool same = true;
            int tactical = 0;
            for (int seed = 60; seed < 64; seed++)
            {
                Match x = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 1) % 5], seed % ArenaLayouts.All.Count, seed % 2 == 0 ? 4 : 2, seed % 2 == 0, 2);
                Match y = CpuMatch(seed, Samples[seed % 5], Samples[(seed + 1) % 5], seed % ArenaLayouts.All.Count, seed % 2 == 0 ? 4 : 2, seed % 2 == 0, 2);
                var hx = new List<ulong>(); var hy = new List<ulong>();
                while (!x.IsOver) { x.Step(); if (x.Tick % 20 == 0) hx.Add(x.StateHash()); }
                while (!y.IsOver) { y.Step(); if (y.Tick % 20 == 0) hy.Add(y.StateHash()); }
                same &= hx.SequenceEqual(hy) && x.Events.Select(e => e.ToString()).SequenceEqual(y.Events.Select(e => e.ToString()));
                tactical += x.Events.Count(e => e.Type >= SimEventType.MineDropped);
            }
            // The hash sees the new state.
            var h1 = new Match(new ArenaConfig(), 1, new Idle(), new Idle());
            var h2 = new Match(new ArenaConfig(), 1, new Idle(), new Idle());
            h2.PressButton(0, OrderButton.EnergyArmor, out _);
            h1.Step(); h2.Step();
            check($"matches with mines, drones, energy routing and the zone replay identically ({tactical} tactical events over 4 matches); StateHash covers the new state", same && tactical > 0 && h1.StateHash() != h2.StateHash());
        }

        // ------------------------------------------------------------ the client's mirror

        private static List<Frame> Frames(Match local)
        {
            var frames = new List<Frame> { Frame.Capture(local, 0) };
            int sent = local.Events.Count;
            while (!local.IsOver)
            {
                local.Step();
                if (local.Tick % 3 == 0 || local.IsOver) { frames.Add(Frame.Capture(local, sent)); sent = local.Events.Count; }
            }
            return frames;
        }

        private static byte[] TacticsBytes(Frame f) => Codec.FrameMessage(new Frame { Tick = f.Tick, Tactics = f.Tactics, Mines = f.Mines, Zone = f.Zone, Drones = f.Drones });

        private static void MirrorChecks(Action<string, bool> check)
        {
            // A CPU-coached match with mines dropped, some revealed and some not.
            Match local = null;
            List<Frame> frames = null;
            MatchSettings settings = null;
            for (int seed = 70; seed < 110; seed++)
            {
                settings = new MatchSettings { Arena = seed % ArenaLayouts.All.Count, Seed = seed, Bots = new[] { Samples[seed % 5], Samples[(seed + 1) % 5] }, Cpu = new[] { true, true } };
                local = MatchSetup.Build(settings);
                frames = Frames(local);
                bool hiddenSome = frames.Any(f => f.Mines.Any(k => k.RevealedTo == 0));
                bool revealedSome = frames.Any(f => f.Mines.Any(k => k.RevealedTo != 0));
                if (hiddenSome && revealedSome && local.Events.Any(e => e.Type == SimEventType.DroneCalled) && local.Zone != null) break;
            }
            int[] teams = local.Robots.Select(r => r.Team).ToArray();
            var start = new MatchStartInfo { RoomId = "T", Settings = settings, Names = local.Robots.Select(r => r.Name).ToArray(), Chassis = local.Robots.Select(r => r.Chassis).ToArray(), Teams = teams };

            // Round trip through the codec.
            bool codec = frames.All(f => TacticsBytes(Codec.ReadFrame(Codec.Body(Codec.FrameMessage(f)))).AsSpan().SequenceEqual(TacticsBytes(f)));

            // Each viewer's frames and mirror: own team's mines and routing; others only what was revealed.
            bool hiddenOk = true, mirrorOk = true, privateOk = true;
            int hiddenSeen = 0, revealedSeen = 0;
            foreach (int viewer in new[] { 0, 1, -1 })
            {
                var view = frames.Select(f => f.For(viewer, teams)).ToList();
                var mirror = new MatchMirror(start);
                foreach (Frame f in view) mirror.Push(f);
                int fi = 0;
                mirrorOk &= MirrorMatches(view[0], frames[0], mirror.Match, viewer, teams);
                while (mirror.Advance())
                {
                    while (fi + 1 < view.Count && view[fi + 1].Tick <= mirror.Match.Tick) fi++;
                    if (view[fi].Tick == mirror.Match.Tick) mirrorOk &= MirrorMatches(view[fi], frames[fi], mirror.Match, viewer, teams);
                }
                for (int i = 0; i < frames.Count; i++)
                {
                    foreach (MineState k in frames[i].Mines)
                    {
                        int team = teams[k.Owner];
                        bool known = viewer < 0 ? k.RevealedTo != 0 : team == viewer || (k.RevealedTo & (1 << viewer)) != 0;
                        bool listed = view[i].Mines.Any(x => x.Id == k.Id);
                        if (known != listed) hiddenOk = false;
                        if (viewer >= 0 && team != viewer) { if (listed) revealedSeen++; else hiddenSeen++; }
                    }
                    for (int r = 0; r < teams.Length; r++)
                        if (teams[r] != viewer && (view[i].Tactics[r].Energy != EnergyMode.Even || view[i].Tactics[r].MinesLeft != -1)) privateOk = false;
                    if (view[i].Events.Any(e => Frame.TeamPrivate(e) && teams[e.Robot] != viewer)) privateOk = false;
                }
            }
            check($"frames carry energy routing, mines, the called drone and the zone exactly through the codec", codec);
            check($"each viewer's frames list only the mines it may know: its own team's, and enemy mines once revealed to it ({hiddenSeen} hidden and {revealedSeen} revealed enemy-mine sightings checked; watchers see revealed ones)", hiddenOk && hiddenSeen > 0 && revealedSeen > 0);
            check("other teams' energy routing and mines left never reach a viewer (Even and -1), nor their mine-drop and energy-switch events", privateOk);
            check("each viewer's mirror equals its frames on every frame: energy routing, mines left, drone, slow, the mines it may know, the zone and hold times", mirrorOk);

            // A mid-match joiner (from the 400th frame), as the opponent of robot 0.
            var late = new MatchMirror(start);
            var lateView = frames.Skip(400).Select(f => f.For(1, teams)).ToList();
            late.Push(lateView[0]);
            bool lateOk = MirrorMatches(lateView[0], frames[400], late.Match, 1, teams) && late.Match.Zone != null == (frames[400].Zone.Active);
            check($"a mid-match joiner's mirror has the zone, hold times, drones and the mines it may know from its first frame (tick {frames[400].Tick})", lateOk);

            // OrdersState carries the new state to the owner's mirror.
            var m = new Match(new ArenaConfig(), 3, new Idle(), new Idle());
            m.PressButton(0, OrderButton.EnergyGuns, out _);
            m.PressButton(0, OrderButton.RepairHull, out _);
            m.PressButton(0, OrderButton.DropMine, out _);
            m.PressButton(0, OrderButton.CallDrone, out _);
            OrdersStateInfo os = Codec.ReadOrdersState(Codec.Body(Codec.OrdersState(OrdersStateInfo.Of(m, 0))));
            var mm = new MatchMirror(new MatchStartInfo { RoomId = "T", Settings = new MatchSettings { Seed = 3, Arena = 0, Bots = new[] { "Brawler", "Dart" } }, Names = new[] { "A", "B" }, Chassis = new[] { ChassisType.Standard, ChassisType.Standard }, Teams = new[] { 0, 1 } });
            mm.ApplyOrders(os);
            check($"OrdersState carries the owner's energy routing, its and the repair cooldown, repair priority, mines left and drone to the mirror (energy {mm.Match.Robots[0].EnergyMode}, {mm.Match.EnergyCooldownLeft(0):0.0} s; {mm.Match.Robots[0].Orders.RepairFirst}, {mm.Match.RepairCooldownLeft(0):0.0} s; {mm.Match.MinesLeft(0)} mines; drone {mm.Match.DroneCalled(0)})",
                mm.Match.Robots[0].EnergyMode == EnergyMode.Guns && Near(mm.Match.EnergyCooldownLeft(0), 8f) && mm.Match.Robots[0].Orders.RepairFirst == RepairPriority.Hull
                && Near(mm.Match.RepairCooldownLeft(0), 5f) && mm.Match.MinesLeft(0) == 2 && mm.Match.DroneCalled(0) && mm.Match.MinesLeft(1) == -1);
        }

        /// <summary>The mirror against the viewer's frame (and the full frame for what everyone shares).</summary>
        private static bool MirrorMatches(Frame view, Frame full, Match mirror, int viewer, int[] teams)
        {
            if (mirror.Tick != view.Tick) return false;
            for (int r = 0; r < teams.Length; r++)
            {
                Robot rb = mirror.Robots[r];
                TacticsState t = view.Tactics[r];
                if (rb.EnergyMode != t.Energy || rb.MinesLeft != t.MinesLeft || rb.DroneCalled != t.DroneCalled || rb.SlowTicksLeft != t.SlowTicks) return false;
                if (teams[r] == viewer && (t.Energy != full.Tactics[r].Energy || t.MinesLeft != full.Tactics[r].MinesLeft)) return false;
            }
            if (mirror.Mines.Count != view.Mines.Length) return false;
            for (int i = 0; i < view.Mines.Length; i++)
            {
                Mine k = mirror.Mines[i];
                MineState s = view.Mines[i];
                if (k.Id != s.Id || !k.Position.Equals(s.Position) || k.Armed != s.Armed || k.Owner != s.Owner || k.Team != teams[s.Owner]) return false;
            }
            ZoneState z = full.Zone;
            if ((mirror.Zone != null) != z.Active) return false;
            if (z.Active && (!mirror.Zone.Center.Equals(z.Center) || mirror.Zone.NextMoveTick != z.NextMoveTick || mirror.ZoneHolder != z.Holder || mirror.ZoneContested != z.Contested)) return false;
            for (int t = 0; t < z.HoldTicks.Length; t++) if (mirror.ZoneHold(t) != z.HoldTicks[t] * mirror.Config.Dt) return false;
            if (mirror.Drones.Count != full.Drones.Length) return false;
            for (int i = 0; i < full.Drones.Length; i++)
                if (mirror.Drones[i].Owner != full.Drones[i].Owner || mirror.Drones[i].ExpireTick != full.Drones[i].ExpireTick) return false;
            return true;
        }

        // ------------------------------------------------------------ sandbox

        /// <summary>The samples, compiled in the sandbox, play CPU-coached matches (zone, mines, repair orders) exactly like the native ones, within budget.</summary>
        private static void SandboxCheck(Action<string, bool> check)
        {
            bool all = true;
            int overruns = 0;
            var lines = new List<string>();
            foreach (string name in Samples)
            {
                CompileResult cr = BotCompiler.Compile(BotSources.Sample(name));
                if (!cr.Success) { all = false; lines.Add(name + ": " + string.Join(" | ", cr.Errors)); continue; }
                LoadedBot lb = LoadedBot.Load(cr.Assembly, cr.BotTypeName);
                for (int seed = 1; seed <= 2; seed++)
                {
                    Match Make(IBot bot)
                    {
                        var mt = new Match(new ArenaConfig(), 200 + seed, bot, new Brawler(), name, "Brawler", null, null);
                        mt.SetCpuCoached(0, true); mt.SetCpuCoached(1, true);
                        mt.PressButton(0, seed == 1 ? OrderButton.ZoneContest : OrderButton.RepairTreads, out _);
                        return mt;
                    }
                    Match native = Make(MatchSetup.MakeSample(name));
                    Match sand = Make(lb.Create());
                    native.RunToEnd(); sand.RunToEnd();
                    overruns += sand.Robots[0].BudgetOverruns;
                    all &= native.Result.Winner == sand.Result.Winner && native.Result.Ticks == sand.Result.Ticks && native.StateHash() == sand.StateHash() && sand.Robots[0].BudgetOverruns == 0;
                }
            }
            check($"the sample bots compile in the sandbox with the zone and repair-priority code and play CPU-coached matches exactly like the native ones, {overruns} budget overruns{(lines.Count > 0 ? ": " + string.Join("; ", lines) : "")}", all && overruns == 0);
        }
    }
}
