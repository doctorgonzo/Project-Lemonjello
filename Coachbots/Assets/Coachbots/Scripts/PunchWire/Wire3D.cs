using System;

namespace Coachbots.PunchWire
{
    /// <summary>A 3D vector. World: X and Z are the ring floor (the sim's X and Y), Y is up. Engine-free.</summary>
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static readonly V3 Zero = new V3(0f, 0f, 0f);
        public static readonly V3 Up = new V3(0f, 1f, 0f);

        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(V3 a, float s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static V3 operator *(float s, V3 a) => new V3(a.X * s, a.Y * s, a.Z * s);

        public float Length => MathF.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Normalized { get { float l = Length; return l > 1e-6f ? this * (1f / l) : new V3(0f, 0f, 1f); } }
        public bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);

        public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static V3 Lerp(V3 a, V3 b, float t) => a + (b - a) * t;
        public static float Distance(V3 a, V3 b) => (a - b).Length;

        public override string ToString() => $"({X:0.#}, {Y:0.#}, {Z:0.#})";
    }

    /// <summary>A 2D point on screen (canvas units, origin at the screen centre, Y up).</summary>
    public struct P2
    {
        public float X, Y;
        public P2(float x, float y) { X = x; Y = y; }
    }

    /// <summary>A colour as plain floats (the view turns it into an engine colour).</summary>
    public struct Rgba
    {
        public float R, G, B, A;
        public Rgba(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }
        public static Rgba Lerp(Rgba a, Rgba b, float t) => new Rgba(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
        public Rgba Scaled(float k) => new Rgba(R * k, G * k, B * k, A);
        public Rgba WithAlpha(float a) => new Rgba(R, G, B, a);
    }

    /// <summary>
    /// A perspective camera: where it is, what it looks at, and its vertical field of view. Projects world points to
    /// screen points (canvas units, origin at the centre) and reports their depth along the view direction.
    /// </summary>
    public sealed class WireCamera
    {
        public V3 Position, Target;
        public float FovDegrees = 52f;
        /// <summary>Screen height in canvas units (the view's orthographic camera spans this).</summary>
        public float ScreenHeight = 1080f;
        public float Near = 12f;

        private V3 _right, _up, _fwd;
        private float _focal;

        public V3 Forward => _fwd;

        /// <summary>Call after moving the camera, before projecting.</summary>
        public void Update()
        {
            _fwd = (Target - Position).Normalized;
            _right = V3.Cross(V3.Up, _fwd).Normalized;
            _up = V3.Cross(_fwd, _right);
            _focal = ScreenHeight * 0.5f / MathF.Tan(FovDegrees * 0.5f * MathF.PI / 180f);
        }

        /// <summary>The point in camera space: X right, Y up, Z depth (forward).</summary>
        public V3 ToCamera(V3 world)
        {
            V3 d = world - Position;
            return new V3(V3.Dot(d, _right), V3.Dot(d, _up), V3.Dot(d, _fwd));
        }

        /// <summary>A camera-space point to the screen (valid only in front of the near plane).</summary>
        public P2 ToScreen(V3 cam) => new P2(cam.X / cam.Z * _focal, cam.Y / cam.Z * _focal);

        /// <summary>Projects a world point; false when it's behind the near plane.</summary>
        public bool Project(V3 world, out P2 screen, out float depth)
        {
            V3 c = ToCamera(world);
            depth = c.Z;
            if (c.Z < Near) { screen = default; return false; }
            screen = ToScreen(c);
            return true;
        }

        /// <summary>Screen size of a length at a depth.</summary>
        public float ScreenSize(float length, float depth) => length * _focal / MathF.Max(depth, Near);

        /// <summary>Clips a world segment to the near plane and projects it; false when it's wholly behind the camera.</summary>
        public bool ProjectSegment(V3 a, V3 b, out P2 sa, out P2 sb, out float depth)
        {
            V3 ca = ToCamera(a), cb = ToCamera(b);
            sa = sb = default; depth = 0f;
            if (ca.Z < Near && cb.Z < Near) return false;
            if (ca.Z < Near) ca = V3.Lerp(ca, cb, (Near - ca.Z) / (cb.Z - ca.Z));
            else if (cb.Z < Near) cb = V3.Lerp(cb, ca, (Near - cb.Z) / (ca.Z - cb.Z));
            sa = ToScreen(ca); sb = ToScreen(cb);
            depth = (ca.Z + cb.Z) * 0.5f;
            return true;
        }
    }
}
