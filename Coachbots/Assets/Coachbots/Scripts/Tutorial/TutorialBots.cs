using System;
using Coachbots.Api;
using Coachbots.Bots.Samples;

namespace Coachbots.Tutorial
{
    /// <summary>
    /// The tutorial's robot before any coaching: a Brawler with one flaw. Once it is close to the enemy it stops and
    /// slugs it out on the spot, which makes it a sitting duck. Orders that pull it somewhere else (retreat, timid,
    /// hug cover, a range, the zone) still move it.
    /// </summary>
    public sealed class Rookie : IBot
    {
        /// <summary>Closer than this to the enemy it parks (inside ArenaConfig.SittingDuckRange, 120).</summary>
        public const float ParkRange = 112f;

        private readonly IBot _inner = new Brawler();
        private Vec2 _enemy;
        private float _seen = -99f;

        public void OnStart(BotInfo info) => _inner.OnStart(info);

        public void OnTick(ISensors s, IControls c)
        {
            _inner.OnTick(s, c);
            float best = float.MaxValue;
            foreach (RadarContact rc in s.Contacts)
                if (rc.Distance < best) { best = rc.Distance; _enemy = rc.Position; _seen = s.Time; }
            if (s.Time - _seen > 1.5f || Vec2.Distance(s.Position, _enemy) > ParkRange) return;
            CoachOrders o = s.Orders;
            bool pulledAway = o.Stance == Stance.Cautious || o.PreferredRange > 0f || o.Cover == CoverUse.HugCover || o.TargetPart != null
                || (o.RetreatBelow > 0f && s.Integrity < o.RetreatBelow + 0.12f)
                || (s.Zone.Active && o.Zone == ZonePolicy.Contest);
            if (!pulledAway) c.Throttle = 0f;
        }
    }

    /// <summary>
    /// The rookie after the KEEP MOVING note: still a brawler, but up close it circles the enemy at full speed
    /// instead of stopping, so it is never a sitting duck and its shots land on the sides and rear.
    /// </summary>
    public sealed class RookieMoving : SampleBotBase
    {
        protected override float MainRange => 250f;
        protected override float BlastCoverAfter => 1f;

        private int _dir = 1;

        protected override void Think(ISensors s, IControls c)
        {
            if (s.Bumped) _dir = -_dir;
            ManageRepairs(s, c, 0.6f, 6f, PartId.FrontHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun,
                PartId.MachineGun, PartId.RearHull, PartId.Radar);

            if (!HasTarget || SecondsSinceSeen(s) > 3f)
            {
                if (WantPickup(s, 20f) && NearestPickup(s, out Vec2 pickup)) { Steer(s, c, GoTo(s, pickup)); c.Throttle = 1f; }
                else Search(s, c);
                c.TurretTurn = 0f;
                return;
            }

            Vec2 target = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, target);
            bool clear = ClearLine(s.Position, target);
            if (!clear && FindFiringSpot(s, target, Range(250f), out Vec2 spot))
            {
                Steer(s, c, GoTo(s, spot));
                c.Throttle = 1f;
            }
            else if (dist > Range(260f))
            {
                float off = Steer(s, c, GoTo(s, target, avoidEnemy: false));
                c.Throttle = MathF.Abs(off) < 60f ? 1f : 0.4f;
            }
            else
            {
                // Close: never stop. Circle it.
                float off = Steer(s, c, Orbit(s, target, Range(190f), Side(_dir)));
                c.Throttle = MathF.Abs(off) < 100f ? 1f : 0.5f;
            }

            float speed = dist < 350f ? Info.MachineGun.ProjectileSpeed : Info.MainGun.ProjectileSpeed;
            ArenaMath.LeadAngle(s.Position, target, TargetVel, speed, out float lead);
            float aimOff = Aim(s, c, lead);
            bool fresh = SecondsSinceSeen(s) < 0.4f;
            if (clear && fresh && MathF.Abs(aimOff) < 3f && s.MainGunReady) c.FireMainGun = true;
            if (clear && fresh && dist < 600f && MathF.Abs(aimOff) < 8f) c.FireMachineGun = true;
        }
    }

    /// <summary>
    /// The rookie after the FIGHT FROM COVER note: it stops charging. It takes its main-gun shot from a spot with a
    /// clear line, then ducks behind cover while the gun reloads, and backs off when the enemy gets close.
    /// </summary>
    public sealed class RookieCover : SampleBotBase
    {
        protected override float MainRange => 380f;
        /// <summary>Never shoots its own cover away.</summary>
        protected override float BlastCoverAfter => -1f;

        private Vec2 _spot;
        private bool _hasSpot;
        private float _spotUntil = -1f;
        private bool _hide;

        protected override void Think(ISensors s, IControls c)
        {
            ManageRepairs(s, c, 0.75f, 6f, PartId.FrontHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun,
                PartId.MachineGun, PartId.RearHull, PartId.Radar);

            if (!HasTarget || SecondsSinceSeen(s) > 4f)
            {
                if (WantPickup(s, 20f) && NearestPickup(s, out Vec2 pickup)) { Steer(s, c, GoTo(s, pickup)); c.Throttle = 1f; }
                else Search(s, c);
                c.TurretTurn = 0f;
                return;
            }

            Vec2 target = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, target);
            bool clear = ClearLine(s.Position, target);
            bool fresh = SecondsSinceSeen(s) < 0.5f;

            // Out to shoot while the gun is ready, back behind cover while it reloads.
            bool hide = s.MainGunCooldown > 0.25f;
            if (hide != _hide || s.Time > _spotUntil || !_hasSpot)
            {
                _hide = hide;
                _hasSpot = hide ? s.Nav.FindCover(target, out _spot) : FindFiringSpot(s, target, Range(380f), out _spot);
                _spotUntil = s.Time + 1f;
            }

            if (_hasSpot && Vec2.Distance(s.Position, _spot) > 22f)
            {
                float off = Steer(s, c, GoTo(s, _spot));
                c.Throttle = MathF.Abs(off) < 80f ? 1f : 0.35f;
            }
            else if (!_hasSpot && dist < Range(260f))
            {
                // Nowhere to hide and it's on top of us: back away, nose toward it.
                Steer(s, c, ArenaMath.AngleTo(s.Position, target));
                c.Throttle = -1f;
            }
            else
            {
                c.Throttle = 0f;
                Steer(s, c, ArenaMath.AngleTo(s.Position, target));
            }

            float speed = dist < 300f ? Info.MachineGun.ProjectileSpeed : Info.MainGun.ProjectileSpeed;
            ArenaMath.LeadAngle(s.Position, target, TargetVel, speed, out float lead);
            float aimOff = Aim(s, c, lead);
            if (clear && fresh && MathF.Abs(aimOff) < 3f && s.MainGunReady) c.FireMainGun = true;
            if (clear && fresh && dist < 450f && MathF.Abs(aimOff) < 8f) c.FireMachineGun = true;
        }
    }

    /// <summary>
    /// The first lesson's opponent: a practice target. It trundles up and down near where it started and plinks with
    /// the machine gun when something comes close. It never uses the main gun and never repairs. Ordered to contest
    /// the zone, it drives to the ring.
    /// </summary>
    public sealed class PracticeTarget : IBot
    {
        private BotInfo _info;
        private Vec2 _home;
        private bool _started;
        private int _dir = 1;

        public void OnStart(BotInfo info) { _info = info; }

        public void OnTick(ISensors s, IControls c)
        {
            if (!_started) { _started = true; _home = s.Position; }
            // Patrol a short vertical line through the starting spot.
            float goalY = _home.Y + _dir * 130f;
            goalY = ArenaMath.Clamp(goalY, 90f, _info.ArenaHeight - 90f);
            if (MathF.Abs(s.Position.Y - goalY) < 25f || s.Bumped) _dir = -_dir;
            // Told to contest the zone, it trundles over to the ring instead.
            bool toZone = s.Zone.Active && s.Orders.Zone == ZonePolicy.Contest;
            Vec2 goal = toZone ? s.Zone.Center : new Vec2(_home.X, goalY);
            float want = toZone ? s.Nav.HeadingTo(goal) : ArenaMath.AngleTo(s.Position, goal);
            float off = ArenaMath.AngleDelta(s.Heading, want);
            c.Turn = ArenaMath.Clamp(off / 20f, -1f, 1f);
            c.Throttle = MathF.Abs(off) < 40f ? (toZone ? 0.7f : 0.45f) : 0f;
            if (toZone && Vec2.Distance(s.Position, goal) < 30f) c.Throttle = 0.25f;
            c.RadarTurn = 1f;

            RadarContact? seen = null;
            foreach (RadarContact rc in s.Contacts) if (seen == null || rc.Distance < seen.Value.Distance) seen = rc;
            if (seen == null) { c.TurretTurn = 0.4f; return; }
            float aim = ArenaMath.AngleDelta(s.TurretHeading, ArenaMath.AngleTo(s.Position, seen.Value.Position));
            c.TurretTurn = ArenaMath.Clamp(aim / 10f, -1f, 1f);
            if (seen.Value.Distance < 420f && MathF.Abs(aim) < 9f) c.FireMachineGun = true;
        }
    }

    /// <summary>
    /// The opponent of the later lessons: a Brawler that never fires its main gun, so fights last long enough to try
    /// the buttons. It still closes in, hoses with the machine gun, repairs and obeys its coach's orders.
    /// </summary>
    public sealed class Sparring : IBot
    {
        private readonly IBot _inner = new Brawler();
        public void OnStart(BotInfo info) => _inner.OnStart(info);
        public void OnTick(ISensors s, IControls c)
        {
            _inner.OnTick(s, c);
            c.FireMainGun = false;
        }
    }
}
