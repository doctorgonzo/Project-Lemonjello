using System;
using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Charges straight at the enemy, keeps its heavy front armor pointed at it, and hoses it with
    /// the machine gun up close. Fires the main gun whenever it lines up. Repairs the front hull first.
    /// </summary>
    public sealed class Brawler : SampleBotBase
    {
        /// <summary>The range this bot normally fights at; coach range orders scale its other distances from it.</summary>
        protected override float MainRange => 250f;

        /// <summary>Eager: shoots away cover that has blocked its shot at an enemy on radar for this many seconds.</summary>
        protected override float BlastCoverAfter => 1f;

        protected override void Think(ISensors s, IControls c)
        {
            ManageRepairs(s, c, 0.6f, 6f, PartId.FrontHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun,
                PartId.MachineGun, PartId.RearHull, PartId.Radar);

            if (!HasTarget || SecondsSinceSeen(s) > 3f)
            {
                if (WantPickup(s, 20f) && NearestPickup(s, out Vec2 pickup))
                {
                    Steer(s, c, GoTo(s, pickup));
                    c.Throttle = 1f;
                }
                else
                {
                    Search(s, c);
                }
                c.TurretTurn = 0f;
                return;
            }

            Vec2 target = PredictedTarget(s);
            float dist = Vec2.Distance(s.Position, target);
            float bearing = ArenaMath.AngleTo(s.Position, target);

            bool clear = ClearLine(s.Position, target);
            if (!clear && FindFiringSpot(s, target, Range(250f), out Vec2 spot))
            {
                // Cover in the way: go around it.
                Steer(s, c, GoTo(s, spot));
                c.Throttle = 1f;
            }
            else
            {
                // Nose (front armor) toward the enemy; ease off when close enough to brawl.
                float off = Steer(s, c, GoTo(s, target, avoidEnemy: false));
                c.Throttle = dist > Range(180f) ? (MathF.Abs(off) < 60f ? 1f : 0.4f) : 0.2f;
            }

            float speed = dist < 350f ? Info.MachineGun.ProjectileSpeed : Info.MainGun.ProjectileSpeed;
            ArenaMath.LeadAngle(s.Position, target, TargetVel, speed, out float lead);
            float aimOff = Aim(s, c, lead);

            bool fresh = SecondsSinceSeen(s) < 0.4f;
            if (clear && fresh && MathF.Abs(aimOff) < 3f && s.MainGunReady) c.FireMainGun = true;
            if (clear && fresh && dist < 600f && MathF.Abs(aimOff) < 8f) c.FireMachineGun = true;
        }
    }
}
