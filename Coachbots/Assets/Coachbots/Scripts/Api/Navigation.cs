using System;
using System.Collections.Generic;

namespace Coachbots.Api
{
    /// <summary>
    /// The arena's built-in navigation service, on <see cref="ISensors.Nav"/>. It knows where every cover
    /// block is and plans routes a robot actually fits through. Cover is destructible (see BotInfo.Cover): every
    /// call answers for the cover standing at that moment, so routes can go through a hole shot in a block once
    /// it is wide enough for a robot, and FindCover never offers cover that is gone. An answer you kept from an
    /// earlier tick can go stale when cover is destroyed, so ask again every so often. Each call costs a fixed number of operations
    /// from your per-tick budget (see <see cref="BotInfo.NavPlanCost"/> and <see cref="BotInfo.NavQueryCost"/>),
    /// so plan when something changes rather than every tick if you're doing a lot of other thinking.
    /// </summary>
    public interface INavigation
    {
        /// <summary>
        /// Shortest route from where you are to <paramref name="goal"/>, around cover and walls. If the goal is
        /// inside cover, the route ends at the nearest reachable spot. The route steers around the enemy where
        /// your radar last saw it (within the last second) unless <paramref name="avoidEnemy"/> is false, which is
        /// what you want when you mean to ram. Routes vary slightly from match to match (corners taken a bit wider,
        /// long straight runs bowed a little), but stay the same within a match. Cost: NavPlanCost.
        /// </summary>
        NavPath PathTo(Vec2 goal, bool avoidEnemy = true);

        /// <summary>
        /// PathTo and NavPath.HeadingFrom in one call: the heading to drive right now to get to the goal.
        /// Cost: NavPlanCost.
        /// </summary>
        float HeadingTo(Vec2 goal, bool avoidEnemy = true);

        /// <summary>
        /// The nearest spot you can drive to that cover hides from <paramref name="threat"/> (shots from there
        /// would hit cover). False if there's none within <paramref name="maxTravel"/> units of driving.
        /// The cover it found can be shot away later: ask again while you're hiding. Cost: NavQueryCost.
        /// </summary>
        bool FindCover(Vec2 threat, out Vec2 spot, float maxTravel = 900f);

        /// <summary>
        /// The nearest spot you can drive to with a clear shot at <paramref name="target"/>, as close as possible
        /// to <paramref name="preferredRange"/> from it (0 = any range). False if there's none within
        /// <paramref name="maxTravel"/>. Cost: NavQueryCost.
        /// </summary>
        bool FindFiringSpot(Vec2 target, float preferredRange, out Vec2 spot, float maxTravel = 900f);

        /// <summary>
        /// A route to the side or rear of an enemy at <paramref name="enemyPosition"/> facing
        /// <paramref name="enemyHeading"/>, ending <paramref name="range"/> units from it, that stays out of
        /// its line of fire where the cover allows. Cost: NavQueryCost.
        /// </summary>
        NavPath FlankRoute(Vec2 enemyPosition, float enemyHeading, float range = 260f);

        /// <summary>True if a robot fits at this point (not in cover, not against a wall). Cost: NavCheckCost.</summary>
        bool IsFree(Vec2 point);

        /// <summary>True if no standing cover blocks a shot along the straight line between two points. Cost: NavCheckCost.</summary>
        bool ClearShot(Vec2 from, Vec2 to);
    }

    /// <summary>A planned route: your position first, then each corner to turn at, then the end point.</summary>
    public sealed class NavPath
    {
        private readonly Vec2[] _points;

        public NavPath(IReadOnlyList<Vec2> points, bool found)
        {
            _points = new Vec2[points?.Count ?? 0];
            for (int i = 0; i < _points.Length; i++) _points[i] = points[i];
            Found = found && _points.Length > 0;
            for (int i = 1; i < _points.Length; i++) Length += Vec2.Distance(_points[i - 1], _points[i]);
        }

        /// <summary>False if no route exists (or the call was refused); Points is then empty.</summary>
        public bool Found { get; }
        /// <summary>Route points, starting at your position when it was planned.</summary>
        public IReadOnlyList<Vec2> Points => _points;
        /// <summary>Driving distance along the route.</summary>
        public float Length { get; }
        /// <summary>Where the route ends.</summary>
        public Vec2 End => _points.Length > 0 ? _points[_points.Length - 1] : Vec2.Zero;

        /// <summary>
        /// The heading to drive from <paramref name="position"/> to follow this route: aims at a point
        /// <paramref name="lookAhead"/> units further along it, so turns are smooth and you rejoin the route if
        /// you drift. Free (no operation cost).
        /// </summary>
        public float HeadingFrom(Vec2 position, float lookAhead = 70f)
        {
            if (_points.Length == 0) return 0f;
            if (_points.Length == 1) return ArenaMath.AngleTo(position, _points[0]);

            // Closest point on the route.
            int bestSeg = 0; float bestT = 0f, bestD = float.MaxValue;
            for (int i = 0; i < _points.Length - 1; i++)
            {
                Vec2 a = _points[i], ab = _points[i + 1] - a;
                float len2 = ab.LengthSquared;
                float t = len2 > 1e-6f ? ArenaMath.Clamp01(Vec2.Dot(position - a, ab) / len2) : 0f;
                float d = Vec2.Distance(position, a + ab * t);
                if (d < bestD) { bestD = d; bestSeg = i; bestT = t; }
            }

            // Walk lookAhead units along from there. Past a corner the look-ahead shrinks with the turn, so the
            // robot aims at the corner itself on sharp turns instead of cutting across the cover it goes around.
            float left = lookAhead;
            Vec2 at = _points[bestSeg] + (_points[bestSeg + 1] - _points[bestSeg]) * bestT;
            for (int i = bestSeg; i < _points.Length - 1; i++)
            {
                Vec2 next = _points[i + 1];
                float seg = Vec2.Distance(at, next);
                if (seg >= left) { at = at + (next - at) * (left / Math.Max(seg, 1e-4f)); left = 0f; break; }
                left -= seg;
                at = next;
                if (i + 2 < _points.Length)
                {
                    Vec2 d0 = (next - _points[i]).Normalized, d1 = (_points[i + 2] - next).Normalized;
                    float straight = Math.Max(0f, Vec2.Dot(d0, d1));
                    left *= straight * straight;
                }
                if (left < 0.5f) break;
            }
            if (Vec2.Distance(position, at) < 1f) at = End;
            return ArenaMath.AngleTo(position, at);
        }

        /// <summary>Driving distance left from <paramref name="position"/> to the end (approximate). Free.</summary>
        public float RemainingFrom(Vec2 position)
        {
            if (_points.Length == 0) return 0f;
            int bestSeg = 0; float bestD = float.MaxValue, bestT = 0f;
            for (int i = 0; i < _points.Length - 1; i++)
            {
                Vec2 a = _points[i], ab = _points[i + 1] - a;
                float len2 = ab.LengthSquared;
                float t = len2 > 1e-6f ? ArenaMath.Clamp01(Vec2.Dot(position - a, ab) / len2) : 0f;
                float d = Vec2.Distance(position, a + ab * t);
                if (d < bestD) { bestD = d; bestSeg = i; bestT = t; }
            }
            if (_points.Length == 1) return Vec2.Distance(position, _points[0]);
            Vec2 at = _points[bestSeg] + (_points[bestSeg + 1] - _points[bestSeg]) * bestT;
            float rest = bestD + Vec2.Distance(at, _points[bestSeg + 1]);
            for (int i = bestSeg + 1; i < _points.Length - 1; i++) rest += Vec2.Distance(_points[i], _points[i + 1]);
            return rest;
        }
    }
}
