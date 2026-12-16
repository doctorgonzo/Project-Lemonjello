using System;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// A computer coach for a robot no human coaches (designer 2026-12-16: it "imitates a player"). It presses the same
    /// order buttons a player has, under the same shared cooldown, and picks and fires an ability. It lives inside the
    /// match and runs at the start of a tick, before orders apply, from match state and its own seeded random stream,
    /// so the same match plays out the same offline, on the server and in a rebuild. Like a human coach it watches the
    /// whole arena (smoke hides a robot from bots, not from coaches).
    ///
    /// Rules, checked four times a second (every 15 ticks), first match wins:
    /// Abilities (once per match):
    ///   EMERGENCY REPAIR when a hull, a tread or the main gun is below 25% (or destroyed);
    ///   SMOKE when integrity is under 50% and it lost integrity in the last 2 seconds;
    ///   OVERDRIVE when the nearest enemy is under 45% integrity, at least 10 points below this robot, and within 700 units.
    ///   In the last 40% of the match the bar drops: repair below 50%, smoke under fire below 70%, overdrive within 450 units.
    /// Buttons (only when the cooldown allows, and at most one non-urgent press every 7-13 seconds):
    ///   RETREAT NOW (urgent) when a hull is below 30%, there's energy to repair with, and no retreat line is set;
    ///   TIMID when integrity is under 40% or 20 points behind the enemy; AGGRESSIVE when 15 points ahead;
    ///   BALANCED when within 8 points after either;
    ///   BLAST COVER once cover has blocked the line to the enemy for 3 seconds;
    ///   the enemy's most damaged part among rear hull, treads and main gun, once one is below 70%;
    ///   CHASE PICKUPS when energy is under 25 and a pickup is out; IGNORE PICKUPS again above 70.
    /// Player decisions (designer 2026-12-16), each under its own limit, so they don't wait for the order buttons:
    ///   ENERGY (8 s cooldown): ARMOR when integrity is under 45% and it lost integrity in the last 2 s; ENGINE when
    ///   retreating, when it wants the zone and is more than 1.5 zone radii from it, or when the enemy is over 650 units
    ///   away; GUNS when the enemy is 250-650 units away with a clear line; otherwise EVEN.
    ///   REPAIR (5 s cooldown): the group (treads, hull, guns) with the most damaged repairable part, once that part is
    ///   below 60% and 15 points worse than the group already named; back to BOT DECIDES once every group is above 80%.
    ///   DROP MINE (at most one every 4 s): when being chased (the enemy within 300 units behind it, closing at 30+
    ///   units/s), or when it stands within 60 units of the zone's edge with an enemy within 600 units.
    ///   CALL DRONE (once): with at least 40 energy (30 for the drone and some to spare) and an enemy within 600 units.
    ///   ZONE: CONTEST at once (an urgent press) when the enemy has held it 8 s or more; otherwise, as a normal press,
    ///   CONTEST when integrity is 45%+ and not 10 points behind, IGNORE when under 35% while the enemy has held it
    ///   under 6 s.
    /// Ability pick, when none was set: half the time the bot's favourite (Brawler and Dart: Overdrive; Skirmisher and
    /// Sniper: Smoke; Titan: Emergency Repair; other bots by chassis, Standard at random), otherwise one of the three at random.
    /// </summary>
    public sealed class CpuCoach
    {
        public const int ThinkEveryTicks = 15;

        private readonly DeterministicRandom _rng;
        private readonly int _robot;
        private int _nextPressTick;
        private float _lastIntegrity = -1f;
        private int _lastHurtTick = -1_000_000;
        private int _blockedSinceTick = -1;
        private int _nextMineTick;

        internal CpuCoach(int seed, int robot)
        {
            _robot = robot;
            _rng = new DeterministicRandom(unchecked(seed * 131 + 7919 * (robot + 1) + 17));
        }

        /// <summary>The ability this coach picks for its robot when none was set.</summary>
        internal AbilityType PickAbility(Robot r)
        {
            AbilityType fav = Favourite(r);
            bool useFav = _rng.NextFloat() < 0.5f;
            int roll = 1 + (int)(_rng.NextFloat() * 3f);
            if (roll > 3) roll = 3;
            return useFav && fav != AbilityType.None ? fav : (AbilityType)roll;
        }

        private static AbilityType Favourite(Robot r)
        {
            string name = r.Bot?.GetType().Name ?? "";
            switch (name)
            {
                case "Brawler": case "Dart": return AbilityType.Overdrive;
                case "Skirmisher": case "Sniper": return AbilityType.Smoke;
                case "Titan": return AbilityType.EmergencyRepair;
            }
            switch (r.Chassis)
            {
                case ChassisType.Dart: return AbilityType.Overdrive;
                case ChassisType.Titan: return AbilityType.EmergencyRepair;
                case ChassisType.Sniper: return AbilityType.Smoke;
                default: return AbilityType.None;
            }
        }

        /// <summary>Called by the match at the start of every tick, before pending orders apply.</summary>
        internal void Tick(Match m)
        {
            Robot me = m.Robots[_robot];
            if (!me.Alive || m.IsOver) return;
            int tick = m.Tick;
            int dtTicks = m.Config.TickRate;

            // Everything happens four times a second: noticing hurt and hiding, then deciding.
            if ((tick + _robot * 4) % ThinkEveryTicks != 0) return;
            float integrity = me.Integrity;
            if (_lastIntegrity >= 0f && integrity < _lastIntegrity - 1e-4f) _lastHurtTick = tick;
            _lastIntegrity = integrity;
            Robot foe = NearestEnemy(m, me);
            bool blocked = foe != null && m.BlockedByCover(me.Position, foe.Position);
            if (!blocked) _blockedSinceTick = -1;
            else if (_blockedSinceTick < 0) _blockedSinceTick = tick;

            bool late = m.Time > m.Config.MaxMatchSeconds * 0.6f;
            bool hurtRecently = tick - _lastHurtTick < 2 * dtTicks;
            if (me.Ability != AbilityType.None && !me.AbilityUsed && !me.AbilityPending && WantAbility(m, me, foe, late, hurtRecently))
                m.UseAbility(_robot, out _);

            Tactics(m, me, foe, blocked, hurtRecently);

            CoachOrders o = me.Orders;
            float enemyHold = EnemyHold(m, me);
            if (m.Zone != null && enemyHold >= 8f && o.Zone != ZonePolicy.Contest && m.OrderCooldownLeft(_robot) <= 0f)
            {
                Press(m, OrderButton.ZoneContest);
                return;
            }
            if (m.OrderCooldownLeft(_robot) > 0f) return;

            // Urgent: get out and repair.
            float hullMin = MathF.Min(Frac(me, PartId.FrontHull), Frac(me, PartId.RearHull));
            if (hullMin < 0.3f && me.Energy >= 15f && o.RetreatBelow <= me.Integrity)
            {
                Press(m, OrderButton.RetreatNow);
                return;
            }
            if (tick < _nextPressTick || foe == null) return;

            float diff = me.Integrity - foe.Integrity;
            OrderButton? press = null;
            if ((me.Integrity < 0.4f || diff < -0.2f) && o.Stance != Stance.Cautious) press = OrderButton.Timid;
            else if (diff > 0.15f && me.Integrity >= 0.4f && o.Stance != Stance.Aggressive) press = OrderButton.Aggressive;
            else if (MathF.Abs(diff) < 0.08f && me.Integrity >= 0.4f && (o.Stance == Stance.Aggressive || o.Stance == Stance.Cautious)) press = OrderButton.Balanced;
            else if (m.Zone != null && o.Zone != ZonePolicy.Contest && me.Integrity >= 0.45f && diff > -0.1f) press = OrderButton.ZoneContest;
            else if (m.Zone != null && o.Zone != ZonePolicy.Ignore && me.Integrity < 0.35f && enemyHold < 6f) press = OrderButton.ZoneIgnore;
            else if (blocked && _blockedSinceTick >= 0 && tick - _blockedSinceTick >= 3 * dtTicks && o.Cover != CoverUse.BlastCover) press = OrderButton.BlastCover;
            else if (WeakestPart(foe, out OrderButton target) && !OrderButtons.IsActive(o, target)) press = target;
            else if (me.Energy < 25f && m.Pickups.Count > 0 && o.Pickups != PickupPolicy.Chase) press = OrderButton.ChasePickups;
            else if (me.Energy > 70f && o.Pickups == PickupPolicy.Chase) press = OrderButton.IgnorePickups;

            if (press != null) Press(m, press.Value);
        }

        /// <summary>Energy routing, repair priority, mines and the drone: each has its own limit, checked every think.</summary>
        private void Tactics(Match m, Robot me, Robot foe, bool blocked, bool hurtRecently)
        {
            int tick = m.Tick;
            float dist = foe == null ? float.MaxValue : Vec2.Distance(me.Position, foe.Position);
            Zone zone = m.Zone;
            bool wantZone = zone != null && me.Orders.Zone != ZonePolicy.Ignore && (me.Orders.Zone == ZonePolicy.Contest || me.Integrity >= 0.4f);
            float zoneDist = zone == null ? float.MaxValue : Vec2.Distance(me.Position, zone.Center);

            if (m.EnergyCooldownLeft(_robot) <= 0f)
            {
                EnergyMode want = EnergyMode.Even;
                bool retreating = me.Orders.RetreatBelow > me.Integrity;
                if (me.Integrity < 0.45f && hurtRecently) want = EnergyMode.Armor;
                else if (retreating || (wantZone && zoneDist > zone.Radius * 1.5f) || (foe != null && dist > 650f)) want = EnergyMode.Engine;
                else if (foe != null && dist >= 250f && !blocked) want = EnergyMode.Guns;
                if (want != me.EnergyMode) m.PressButton(_robot, OrderButtons.EnergyButton(want), out _);
            }

            if (m.RepairCooldownLeft(_robot) <= 0f)
            {
                RepairPriority group = WorstGroup(me, out float worst, out float best);
                RepairPriority cur = me.Orders.RepairFirst;
                float curWorst = cur == RepairPriority.BotDecides ? 1f : GroupWorst(me, cur);
                OrderButton? b = null;
                // A new group only once it is clearly worse off than the one already named (15 points), so it doesn't flip.
                if (worst < 0.6f && group != cur && worst < curWorst - 0.15f) b = group == RepairPriority.Treads ? OrderButton.RepairTreads : group == RepairPriority.Hull ? OrderButton.RepairHull : OrderButton.RepairGuns;
                else if (best > 0.8f && worst > 0.8f && me.Orders.RepairFirst != RepairPriority.BotDecides) b = OrderButton.RepairBotDecides;
                if (b != null) m.PressButton(_robot, b.Value, out _);
            }

            if (m.MinesLeft(_robot) > 0 && tick >= _nextMineTick && foe != null)
            {
                Vec2 toMe = me.Position - foe.Position;
                float behind = MathF.Abs(ArenaMath.AngleDelta(me.Heading, (foe.Position - me.Position).Angle));
                bool chased = dist < 300f && behind > 120f && dist > 1f && Vec2.Dot(foe.Velocity, toMe / dist) > 30f;
                bool zoneEdge = zone != null && MathF.Abs(zoneDist - zone.Radius) < 60f && dist < 600f;
                if ((chased || zoneEdge) && m.PressButton(_robot, OrderButton.DropMine, out _))
                    _nextMineTick = tick + 4 * m.Config.TickRate;
            }

            if (!m.DroneCalled(_robot) && me.Energy >= m.Config.CallDroneEnergy + 10f && foe != null && dist < 600f)
                m.PressButton(_robot, OrderButton.CallDrone, out _);
        }

        /// <summary>The repair group whose most damaged repairable part is lowest (its fraction), and the best group's worst.</summary>
        private static RepairPriority WorstGroup(Robot me, out float worst, out float bestOfGroups)
        {
            RepairPriority pick = RepairPriority.BotDecides;
            worst = 1f; bestOfGroups = 0f;
            foreach (RepairPriority g in Groups)
            {
                float w = 1f;
                foreach (PartState p in me.Parts)
                    if (p.Damaged && InGroup(p.Id, g)) w = MathF.Min(w, p.Fraction);
                if (w < worst) { worst = w; pick = g; }
                bestOfGroups = MathF.Max(bestOfGroups, w);
            }
            return pick;
        }

        private static float GroupWorst(Robot me, RepairPriority g)
        {
            float w = 1f;
            foreach (PartState p in me.Parts) if (p.Damaged && InGroup(p.Id, g)) w = MathF.Min(w, p.Fraction);
            return w;
        }

        private static readonly RepairPriority[] Groups = { RepairPriority.Treads, RepairPriority.Hull, RepairPriority.Guns };

        private static bool InGroup(PartId p, RepairPriority g) =>
            g == RepairPriority.Treads ? p == PartId.TreadLeft || p == PartId.TreadRight
            : g == RepairPriority.Hull ? p == PartId.FrontHull || p == PartId.RearHull
            : g == RepairPriority.Guns && (p == PartId.MainGun || p == PartId.SecondMainGun || p == PartId.MachineGun);

        private static float EnemyHold(Match m, Robot me)
        {
            float h = 0f;
            foreach (Robot o in m.Robots) if (o.Team != me.Team) h = MathF.Max(h, m.ZoneHold(o.Team));
            return h;
        }

        private void Press(Match m, OrderButton b)
        {
            if (!m.PressButton(_robot, b, out _)) return;
            _nextPressTick = m.Tick + (int)(m.Config.TickRate * (7f + 6f * _rng.NextFloat()));
        }

        private static bool WantAbility(Match m, Robot me, Robot foe, bool late, bool hurtRecently)
        {
            switch (me.Ability)
            {
                case AbilityType.EmergencyRepair:
                {
                    float worst = 1f;
                    foreach (PartId p in VitalParts)
                        if (me.Part(p).MaxHealth > 0f) worst = MathF.Min(worst, me.Part(p).Fraction);
                    return worst < (late ? 0.5f : 0.25f);
                }
                case AbilityType.Smoke:
                    return hurtRecently && me.Integrity < (late ? 0.7f : 0.5f);
                case AbilityType.Overdrive:
                {
                    if (foe == null) return false;
                    float dist = Vec2.Distance(me.Position, foe.Position);
                    if (late && dist < 450f) return true;
                    return foe.Integrity < 0.45f && foe.Integrity < me.Integrity - 0.1f && dist < 700f;
                }
                default: return false;
            }
        }

        /// <summary>The enemy's most damaged part among the ones the TARGET buttons name, if one is below 70%.</summary>
        private static bool WeakestPart(Robot foe, out OrderButton button)
        {
            button = OrderButton.TargetRear;
            float best = 0.7f;
            bool found = false;
            for (int i = 0; i < TargetParts.Length; i++)
            {
                PartState s = foe.Part(TargetParts[i]);
                if (!s.Mounted || s.Destroyed || s.Fraction >= best) continue;
                best = s.Fraction; button = TargetButtons[i]; found = true;
            }
            return found;
        }

        private static readonly PartId[] TargetParts = { PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun };
        private static readonly OrderButton[] TargetButtons = { OrderButton.TargetRear, OrderButton.TargetLeftTread, OrderButton.TargetRightTread, OrderButton.TargetGun };
        private static readonly PartId[] VitalParts = { PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun };

        private static float Frac(Robot r, PartId p) => r.Part(p).Fraction;

        private static Robot NearestEnemy(Match m, Robot me)
        {
            Robot best = null;
            float bestD = float.MaxValue;
            foreach (Robot o in m.Robots)
            {
                if (o == me || !o.Alive || o.Team == me.Team) continue;
                float d = Vec2.Distance(me.Position, o.Position);
                if (d < bestD) { bestD = d; best = o; }
            }
            return best;
        }
    }
}
