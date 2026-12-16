using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Coachbots.Viewer
{
    public enum TextAlign { Left, Center, Right }

    /// <summary>
    /// Immediate-mode vector drawing into one dynamic mesh: call Begin(), draw, then End() each frame.
    /// Lines get a soft halo under a bright core; with additive blending and bloom this reads as neon.
    /// A simple transform (offset, rotation, scale) can be pushed for drawing in a robot's local frame.
    /// </summary>
    public sealed class NeonCanvas
    {
        public float HaloWidthMultiplier = 3.2f;
        public float HaloAlpha = 0.16f;

        private readonly Mesh _mesh;
        private readonly List<Vector3> _verts = new List<Vector3>(65536);
        private readonly List<Color> _colors = new List<Color>(65536);
        private readonly List<int> _tris = new List<int>(131072);

        private Vector2 _offset;
        private float _cos = 1f, _sin;
        private float _scale = 1f;
        private readonly Stack<(Vector2, float, float, float)> _stack = new Stack<(Vector2, float, float, float)>();

        public Mesh Mesh => _mesh;

        public NeonCanvas()
        {
            _mesh = new Mesh { name = "NeonCanvas", indexFormat = IndexFormat.UInt32 };
            _mesh.MarkDynamic();
        }

        public void Begin()
        {
            _verts.Clear(); _colors.Clear(); _tris.Clear();
            _stack.Clear();
            ResetTransform();
        }

        public void End()
        {
            _mesh.Clear();
            _mesh.SetVertices(_verts);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_tris, 0, false);
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(100000f, 100000f, 10f));
        }

        // ------------------------------------------------------------ transform

        public void ResetTransform() { _offset = Vector2.zero; _cos = 1f; _sin = 0f; _scale = 1f; }

        /// <summary>Draw subsequent shapes in a local frame: rotate, scale, then move to offset.</summary>
        public void PushTransform(Vector2 offset, float rotationDeg, float scale = 1f)
        {
            _stack.Push((_offset, _cos, _sin, _scale));
            // Compose with the current transform.
            Vector2 o = Apply(offset);
            float r = rotationDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(r), s = Mathf.Sin(r);
            float nc = _cos * c - _sin * s, ns = _sin * c + _cos * s;
            _offset = o; _cos = nc; _sin = ns; _scale *= scale;
        }

        public void PopTransform()
        {
            (Vector2 o, float c, float s, float sc) = _stack.Pop();
            _offset = o; _cos = c; _sin = s; _scale = sc;
        }

        private Vector2 Apply(Vector2 p) =>
            new Vector2((p.x * _cos - p.y * _sin) * _scale + _offset.x, (p.x * _sin + p.y * _cos) * _scale + _offset.y);

        public float CurrentScale => _scale;

        // ------------------------------------------------------------ raw geometry (world space)

        /// <summary>Multiplies everything drawn while it is below 1 (the dimmed match behind the title menu).</summary>
        public float Fade = 1f;

        private void RawQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            if (Fade < 1f) { ca.a *= Fade; cb.a *= Fade; cc.a *= Fade; cd.a *= Fade; }
            int i = _verts.Count;
            _verts.Add(a); _verts.Add(b); _verts.Add(c); _verts.Add(d);
            _colors.Add(ca); _colors.Add(cb); _colors.Add(cc); _colors.Add(cd);
            _tris.Add(i); _tris.Add(i + 1); _tris.Add(i + 2);
            _tris.Add(i); _tris.Add(i + 2); _tris.Add(i + 3);
        }

        private void RawTri(Vector2 a, Vector2 b, Vector2 c, Color ca, Color cb, Color cc)
        {
            if (Fade < 1f) { ca.a *= Fade; cb.a *= Fade; cc.a *= Fade; }
            int i = _verts.Count;
            _verts.Add(a); _verts.Add(b); _verts.Add(c);
            _colors.Add(ca); _colors.Add(cb); _colors.Add(cc);
            _tris.Add(i); _tris.Add(i + 1); _tris.Add(i + 2);
        }

        private void RawSegment(Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector2 dir = d / len;
            Vector2 n = new Vector2(-dir.y, dir.x) * (width * 0.5f);
            // Extend slightly along the line so joints overlap without gaps.
            Vector2 e = dir * (width * 0.35f);
            RawQuad(a - e - n, b + e - n, b + e + n, a - e + n, color, color, color, color);
        }

        // ------------------------------------------------------------ primitives (local space)

        /// <param name="glow">0 = no halo, 1 = normal halo, more = stronger.</param>
        public void Line(Vector2 a, Vector2 b, float width, Color color, float glow = 1f)
        {
            Vector2 wa = Apply(a), wb = Apply(b);
            float w = width * _scale;
            if (glow > 0f)
            {
                Color h = color; h.a *= HaloAlpha * glow;
                RawSegment(wa, wb, w * HaloWidthMultiplier, h);
            }
            RawSegment(wa, wb, w, color);
        }

        public void Polyline(IList<Vector2> pts, bool closed, float width, Color color, float glow = 1f)
        {
            int n = pts.Count;
            for (int i = 0; i < n - 1; i++) Line(pts[i], pts[i + 1], width, color, glow);
            if (closed && n > 2) Line(pts[n - 1], pts[0], width, color, glow);
        }

        public void Dashed(Vector2 a, Vector2 b, float dash, float gap, float width, Color color, float glow = 0.5f)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Vector2 dir = d / len;
            for (float t = 0f; t < len; t += dash + gap)
                Line(a + dir * t, a + dir * Mathf.Min(t + dash, len), width, color, glow);
        }

        public void Rect(Vector2 min, Vector2 max, float width, Color color, float glow = 1f)
        {
            Vector2 b = new Vector2(max.x, min.y), d = new Vector2(min.x, max.y);
            Line(min, b, width, color, glow); Line(b, max, width, color, glow);
            Line(max, d, width, color, glow); Line(d, min, width, color, glow);
        }

        public void DashedRect(Vector2 min, Vector2 max, float dash, float gap, float width, Color color, float glow = 0.5f)
        {
            Vector2 b = new Vector2(max.x, min.y), d = new Vector2(min.x, max.y);
            Dashed(min, b, dash, gap, width, color, glow); Dashed(b, max, dash, gap, width, color, glow);
            Dashed(max, d, dash, gap, width, color, glow); Dashed(d, min, dash, gap, width, color, glow);
        }

        public void FillRect(Vector2 min, Vector2 max, Color color)
        {
            RawQuad(Apply(min), Apply(new Vector2(max.x, min.y)), Apply(max), Apply(new Vector2(min.x, max.y)), color, color, color, color);
        }

        public void FillRectGradient(Vector2 min, Vector2 max, Color left, Color right)
        {
            RawQuad(Apply(min), Apply(new Vector2(max.x, min.y)), Apply(max), Apply(new Vector2(min.x, max.y)), left, right, right, left);
        }

        public void Circle(Vector2 c, float r, float width, Color color, float glow = 1f, int segments = 32)
        {
            Arc(c, r, 0f, 360f, width, color, glow, segments);
        }

        public void Arc(Vector2 c, float r, float fromDeg, float toDeg, float width, Color color, float glow = 1f, int segments = 32)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(segments * Mathf.Abs(toDeg - fromDeg) / 360f));
            Vector2 prev = c + Dir(fromDeg) * r;
            for (int i = 1; i <= n; i++)
            {
                Vector2 p = c + Dir(Mathf.Lerp(fromDeg, toDeg, (float)i / n)) * r;
                Line(prev, p, width, color, glow);
                prev = p;
            }
        }

        public void FillCircle(Vector2 c, float r, Color color, int segments = 24)
        {
            FillSector(c, r, 0f, 360f, color, color, segments);
        }

        public void FillSector(Vector2 c, float r, float fromDeg, float toDeg, Color centerColor, Color edgeColor, int segments = 32)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(segments * Mathf.Abs(toDeg - fromDeg) / 360f));
            Vector2 wc = Apply(c);
            Vector2 prev = Apply(c + Dir(fromDeg) * r);
            for (int i = 1; i <= n; i++)
            {
                Vector2 p = Apply(c + Dir(Mathf.Lerp(fromDeg, toDeg, (float)i / n)) * r);
                RawTri(wc, prev, p, centerColor, edgeColor, edgeColor);
                prev = p;
            }
        }

        public void FillPolygon(IList<Vector2> pts, Color color)
        {
            Vector2 a = Apply(pts[0]);
            for (int i = 1; i < pts.Count - 1; i++) RawTri(a, Apply(pts[i]), Apply(pts[i + 1]), color, color, color);
        }

        // ------------------------------------------------------------ text

        /// <summary>Draws text with the vector stroke font. Position is the baseline at the alignment point.</summary>
        public void Text(string text, Vector2 pos, float height, Color color, TextAlign align = TextAlign.Left, float glow = 0.6f, float weight = 0.13f)
        {
            if (string.IsNullOrEmpty(text)) return;
            float scale = height / StrokeFont.GlyphHeight;
            float width = StrokeFont.Measure(text, height);
            float x = align == TextAlign.Left ? pos.x : align == TextAlign.Center ? pos.x - width * 0.5f : pos.x - width;
            float stroke = Mathf.Max(0.8f, height * weight);
            foreach (char ch in text)
            {
                Vector2[][] g = StrokeFont.Glyph(ch);
                if (g != null)
                {
                    foreach (Vector2[] poly in g)
                    {
                        if (poly.Length == 1)
                        {
                            Vector2 p = new Vector2(x, pos.y) + poly[0] * scale;
                            Line(p, p + new Vector2(0.01f, 0f), stroke, color, glow);
                            continue;
                        }
                        for (int i = 0; i < poly.Length - 1; i++)
                            Line(new Vector2(x, pos.y) + poly[i] * scale, new Vector2(x, pos.y) + poly[i + 1] * scale, stroke, color, glow);
                    }
                }
                x += StrokeFont.Advance * scale;
            }
        }

        public static Vector2 Dir(float deg)
        {
            float r = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
        }
    }
}
