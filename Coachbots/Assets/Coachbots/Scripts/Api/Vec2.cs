using System;

namespace Coachbots.Api
{
    /// <summary>
    /// A 2D vector in arena units. X points right, Y points up.
    /// Angles are in degrees: 0 = +X (east), 90 = +Y (north), counter-clockwise is positive.
    /// </summary>
    public readonly struct Vec2 : IEquatable<Vec2>
    {
        public readonly float X;
        public readonly float Y;

        public Vec2(float x, float y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0f, 0f);

        public float Length => MathF.Sqrt(X * X + Y * Y);
        public float LengthSquared => X * X + Y * Y;

        /// <summary>Unit vector in the same direction, or Zero if this is Zero.</summary>
        public Vec2 Normalized
        {
            get
            {
                float len = Length;
                return len > 1e-6f ? new Vec2(X / len, Y / len) : Zero;
            }
        }

        /// <summary>The direction of this vector as an angle in degrees, -180 to 180.</summary>
        public float Angle => MathF.Atan2(Y, X) * ArenaMath.RadToDeg;

        public static Vec2 FromAngle(float degrees, float length = 1f)
        {
            float r = degrees * ArenaMath.DegToRad;
            return new Vec2(MathF.Cos(r) * length, MathF.Sin(r) * length);
        }

        public Vec2 Rotated(float degrees)
        {
            float r = degrees * ArenaMath.DegToRad;
            float c = MathF.Cos(r), s = MathF.Sin(r);
            return new Vec2(X * c - Y * s, X * s + Y * c);
        }

        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
        public static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
        public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.X, -a.Y);
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator *(float s, Vec2 a) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator /(Vec2 a, float s) => new Vec2(a.X / s, a.Y / s);

        public bool Equals(Vec2 other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is Vec2 v && Equals(v);
        public override int GetHashCode() => (X.GetHashCode() * 397) ^ Y.GetHashCode();
        public override string ToString() => $"({X:0.#}, {Y:0.#})";
    }
}
