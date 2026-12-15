using System;
using System.Linq;
using Coachbots.Api;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>A bot driven by a lambda, for rule checks.</summary>
    public sealed class ScriptedBot : IBot
    {
        private readonly Action<ISensors, IControls> _tick;
        public ISensors Last;
        public ScriptedBot(Action<ISensors, IControls> tick) { _tick = tick; }
        public void OnStart(BotInfo info) { }
        public void OnTick(ISensors s, IControls c) { Last = s; _tick?.Invoke(s, c); }
    }

    public static class RuleChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Rules");
            SittingDuckChecks(check);
            var cfg = new ArenaConfig { PickupMinInterval = 999, PickupMaxInterval = 999 };

            // Radar: still vs moving.
            float stillRange = 0, movingRange = 0;
            var still = new ScriptedBot((s, c) => { c.Throttle = 0; stillRange = s.RadarRange; });
            var mover = new ScriptedBot((s, c) => { c.Throttle = 1; c.Turn = 0.3f; movingRange = s.RadarRange; });
            var m = new Match(cfg, 1, still, mover);
            for (int i = 0; i < 120; i++) m.Step();
            check($"opening boost: 2x radar for the first 5 s, even moving ({movingRange:0})", Math.Abs(movingRange - cfg.RadarRange * 2f) < 1f);
            for (int i = 0; i < 300; i++) m.Step();
            check($"radar still = {cfg.RadarStillRangeMultiplier}x ({stillRange:0})", Math.Abs(stillRange - cfg.RadarRange * cfg.RadarStillRangeMultiplier) < 1f);
            check($"radar moving = {cfg.RadarMovingRangeMultiplier}x ({movingRange:0})", Math.Abs(movingRange - cfg.RadarRange * cfg.RadarMovingRangeMultiplier) < 1f);

            // Repair: no firing, half speed.
            bool mgReadyWhileRepairing = true;
            float repairSpeed = 0;
            var repairer = new ScriptedBot((s, c) =>
            {
                c.Repair = PartId.FrontHull; c.Throttle = 1; c.FireMachineGun = true; c.FireMainGun = true;
                if (s.Repairing != null) { mgReadyWhileRepairing &= !s.MachineGunReady; repairSpeed = s.Speed; }
            });
            m = new Match(cfg, 2, repairer, new ScriptedBot(null));
            m.Robots[0].Part(PartId.FrontHull).Health = 20f; // needs ~10 s of repair
            for (int i = 0; i < 180; i++) m.Step();
            int shots = m.Events.Count(e => e.Type == SimEventType.Fired && e.Robot == 0);
            check("no shots fired while repairing", shots == 0);
            check("guns report not ready while repairing", mgReadyWhileRepairing);
            check($"half speed while repairing ({repairSpeed:0})", Math.Abs(repairSpeed - cfg.TopSpeed * 0.5f) < 1f);

            // Ramming: armored part takes nothing, unarmored part takes a little; armor untouched.
            var a = new ScriptedBot((s, c) => c.Throttle = 1);
            var b = new ScriptedBot((s, c) => c.Throttle = 1);
            m = new Match(cfg, 3, a, b);
            m.Robots[0].Position = new Vec2(700, 450);
            m.Robots[1].Position = new Vec2(900, 450);
            m.Robots[1].Part(PartId.FrontHull).Armor = 0f;
            float armorA = m.Robots[0].Part(PartId.FrontHull).Armor;
            for (int i = 0; i < 90; i++) m.Step();
            var rams = m.Events.Where(e => e.Type == SimEventType.Hit && e.Weapon == WeaponType.Ram).ToList();
            float toA = rams.Where(e => e.Robot == 0).Sum(e => e.Value);
            float toB = rams.Where(e => e.Robot == 1).Sum(e => e.Value);
            check($"ram happened ({rams.Count} ram hits)", rams.Count >= 2);
            check($"armored front hull takes no ram damage ({toA:0.##})", toA == 0f);
            check($"unarmored front hull takes a little ram damage ({toB:0.##})", toB > 0f && toB <= cfg.RamDamageAtTopSpeed * 2.1f);
            check("ram doesn't wear armor", m.Robots[0].Part(PartId.FrontHull).Armor == armorA);

            // Pickups: only visible on radar.
            cfg = new ArenaConfig { PickupMinInterval = 0.5f, PickupMaxInterval = 0.5f };
            int seenWhileLookingAway = 0;
            var blind = new ScriptedBot((s, c) => { c.RadarTurn = 0; seenWhileLookingAway += s.Pickups.Count; });
            m = new Match(cfg, 4, blind, new ScriptedBot(null));
            for (int i = 0; i < 300; i++) m.Step();
            Robot r0 = m.Robots[0];
            float range = r0.CurrentRadarRange(cfg);
            int onField = m.Pickups.Count;
            int inCone = m.Pickups.Count(p => m.InRadarCone(r0, p.Position, range, out _, out _));
            bool allReportedInCone = r0.PickupsThisTick.All(p => m.InRadarCone(r0, p.Position, range, out _, out _));
            check($"only pickups in the radar cone are reported ({onField} on field, {inCone} in cone, {r0.PickupsThisTick.Count} reported)",
                allReportedInCone && r0.PickupsThisTick.Count <= inCone && onField > 0);
        }

        /// <summary>Stopped up close for longer than the grace period: extra damage until you move.</summary>
        private static void SittingDuckChecks(Action<string, bool> check)
        {
            var cfg = new ArenaConfig { PickupMinInterval = 999, PickupMaxInterval = 999, CustomSpawns = true,
                Spawn0X = 750, Spawn0Y = 450, Spawn0Heading = 0, Spawn1X = 850, Spawn1Y = 450, Spawn1Heading = 180 };
            var shooter = new ScriptedBot((s, c) => { c.Throttle = 0; c.FireMainGun = true; });
            var sitter = new ScriptedBot((s, c) => { c.Throttle = 0; });
            var m = new Match(cfg, 5, shooter, sitter);
            for (int i = 0; i < 60 * 6; i++) m.Step();
            SimEvent duck = m.Events.FirstOrDefault(e => e.Type == SimEventType.SittingDuck && e.Robot == 1);
            check($"robot stopped 100 units from the enemy becomes a sitting duck after {cfg.SittingDuckGraceSeconds:0.##}s (at {duck?.Tick / 60f:0.00}s)",
                duck != null && Math.Abs(duck.Tick - cfg.SittingDuckGraceSeconds * cfg.TickRate) <= 2);
            var hits = m.Events.Where(e => e.Type == SimEventType.Hit && e.Robot == 1 && e.Weapon == WeaponType.MainGun && e.Value > 0).ToList();
            var health = new System.Collections.Generic.Dictionary<PartId, float>();
            bool before = false, after = false, ok = true;
            foreach (SimEvent h in hits)
            {
                float baseDmg = cfg.MainGun.Damage - h.Value2;
                bool isDuck = duck != null && h.Tick > duck.Tick;
                float expected = baseDmg * (isDuck ? cfg.SittingDuckDamageMultiplier : 1f);
                if (h.Value < expected - 0.01f && m.Events.Any(e => e.Type == SimEventType.PartDestroyed && e.Tick == h.Tick)) continue; // capped by remaining health
                if (Math.Abs(h.Value - expected) > 0.01f) ok = false;
                if (isDuck) after = true; else before = true;
            }
            check($"hits before the grace period do normal damage, after it x{cfg.SittingDuckDamageMultiplier} ({hits.Count} main-gun hits)", ok && before && after);

            // Circles clockwise just right of the other robot, passing within 110 units of it every lap.
            var circler = new ScriptedBot((s, c) => { c.Throttle = 1; c.Turn = -1; });
            cfg.Spawn1X = 860; cfg.Spawn1Heading = 90;
            var m2 = new Match(cfg, 5, new ScriptedBot((s, c) => { c.Throttle = 0; }), circler);
            for (int i = 0; i < 60 * 4; i++) m2.Step();
            check("a robot that keeps moving up close is never a sitting duck", !m2.Events.Any(e => e.Type == SimEventType.SittingDuck && e.Robot == 1));
            check("the sitting duck sees it on its own sensors", sitter.Last != null && sitter.Last.SittingDuck && sitter.Last.StillUpCloseSeconds > 1f);
        }
    }
}
