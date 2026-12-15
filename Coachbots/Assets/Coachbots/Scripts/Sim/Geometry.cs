using System;
using Coachbots.Api;

namespace Coachbots.Sim
{
    public static class Geometry
    {
        /// <summary>
        /// Where a moving point (start + delta * t, t from 0 to 1) first enters an axis-aligned box.
        /// Returns the entry t and the outward normal of the face it entered through.
        /// A segment that starts inside the box hits at t = 0, with the normal facing back along the motion.
        /// </summary>
        public static bool SegmentVsBox(Vec2 start, Vec2 delta, float minX, float minY, float maxX, float maxY,
            out float t, out Vec2 normal)
        {
            float tMin = 0f, tMax = 1f;
            normal = Vec2.Zero;

            if (!Axis(start.X, delta.X, minX, maxX, new Vec2(-1f, 0f), new Vec2(1f, 0f), ref tMin, ref tMax, ref normal) ||
                !Axis(start.Y, delta.Y, minY, maxY, new Vec2(0f, -1f), new Vec2(0f, 1f), ref tMin, ref tMax, ref normal))
            {
                t = 0f;
                return false;
            }

            if (normal.X == 0f && normal.Y == 0f)
            {
                // Started inside the box.
                Vec2 back = (-delta).Normalized;
                normal = MathF.Abs(back.X) >= MathF.Abs(back.Y)
                    ? new Vec2(MathF.Sign(back.X), 0f)
                    : new Vec2(0f, MathF.Sign(back.Y));
            }
            t = tMin;
            return true;
        }

        private static bool Axis(float s, float d, float min, float max, Vec2 minNormal, Vec2 maxNormal,
            ref float tMin, ref float tMax, ref Vec2 normal)
        {
            if (MathF.Abs(d) < 1e-8f)
                return s >= min && s <= max;

            float t1 = (min - s) / d, t2 = (max - s) / d;
            Vec2 n1 = minNormal, n2 = maxNormal;
            if (t1 > t2) { float tt = t1; t1 = t2; t2 = tt; Vec2 nn = n1; n1 = n2; n2 = nn; }
            if (t1 > tMin) { tMin = t1; normal = n1; }
            if (t2 < tMax) tMax = t2;
            return tMin <= tMax;
        }
    }
}
