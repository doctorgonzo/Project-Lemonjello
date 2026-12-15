using System;

namespace Coachbots.Api
{
    /// <summary>Angle and aiming helpers for bots. All angles are in degrees.</summary>
    public static class ArenaMath
    {
        public const float DegToRad = MathF.PI / 180f;
        public const float RadToDeg = 180f / MathF.PI;

        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => Clamp(v, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        /// <summary>Wraps an angle into the range -180 to 180.</summary>
        public static float NormalizeAngle(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            if (degrees <= -180f) degrees += 360f;
            return degrees;
        }

        /// <summary>The shortest signed turn from one angle to another, -180 to 180. Positive = counter-clockwise.</summary>
        public static float AngleDelta(float from, float to) => NormalizeAngle(to - from);

        /// <summary>The absolute angle pointing from one position to another.</summary>
        public static float AngleTo(Vec2 from, Vec2 to) => (to - from).Angle;

        /// <summary>
        /// A turn input (-1 to 1) that turns from the current heading toward a target angle,
        /// slowing down near the target so it doesn't overshoot.
        /// </summary>
        /// <param name="maxTurnPerTick">Degrees the part can turn in one tick at full input (turn rate / tick rate).</param>
        public static float TurnToward(float currentHeading, float targetAngle, float maxTurnPerTick)
        {
            float delta = AngleDelta(currentHeading, targetAngle);
            if (maxTurnPerTick <= 0f) return 0f;
            return Clamp(delta / maxTurnPerTick, -1f, 1f);
        }

        /// <summary>
        /// The angle to fire at so a projectile meets a target moving at constant velocity.
        /// Returns false (and the direct angle) if no intercept is possible.
        /// </summary>
        public static bool LeadAngle(Vec2 shooter, Vec2 target, Vec2 targetVelocity, float projectileSpeed, out float angle)
        {
            Vec2 d = target - shooter;
            float a = targetVelocity.LengthSquared - projectileSpeed * projectileSpeed;
            float b = 2f * Vec2.Dot(d, targetVelocity);
            float c = d.LengthSquared;
            float t;
            if (MathF.Abs(a) < 1e-4f)
            {
                t = MathF.Abs(b) < 1e-6f ? -1f : -c / b;
            }
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc < 0f) { angle = d.Angle; return false; }
                float sq = MathF.Sqrt(disc);
                float t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
                t = MathF.Min(t1, t2);
                if (t < 0f) t = MathF.Max(t1, t2);
            }
            if (t < 0f) { angle = d.Angle; return false; }
            angle = (d + targetVelocity * t).Angle;
            return true;
        }
    }
}
