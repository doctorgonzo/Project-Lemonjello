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

        // Text goes into its own mesh (the font atlas), drawn by the text camera after bloom so letters stay sharp.
        private readonly Mesh _textMesh;
        private readonly List<Vector3> _textVerts = new List<Vector3>(16384);
        private readonly List<Color> _textColors = new List<Color>(16384);
        private readonly List<Vector4> _textUvs = new List<Vector4>(16384);
        private readonly List<int> _textTris = new List<int>(24576);

        public Mesh Mesh => _mesh;
        public Mesh TextMesh => _textMesh;

        /// <summary>World units per screen pixel and the world position of a pixel corner, set each frame by the viewer
        /// so unrotated text lands on whole pixels. 0 = no snapping.</summary>
        public float PixelSize;
        /// <summary>No text is drawn smaller than this (world units); 0 = as asked.</summary>
        public float MinTextHeight;
        public Vector2 PixelOrigin;
        /// <summary>Draws lowercase as lowercase (code); everything else in the game is capitals.</summary>
        public bool KeepCase;
        /// <summary>For layout checks: when set, every line of text drawn and where (what a backdrop covers is taken out).</summary>
        public List<(string text, Rect rect, float alpha)> TextLog;

        public NeonCanvas()
        {
            _mesh = new Mesh { name = "NeonCanvas", indexFormat = IndexFormat.UInt32 };
            _mesh.MarkDynamic();
            _textMesh = new Mesh { name = "NeonText", indexFormat = IndexFormat.UInt32 };
            _textMesh.MarkDynamic();
        }

        public void Begin()
        {
            _verts.Clear(); _colors.Clear(); _tris.Clear();
            _textVerts.Clear(); _textColors.Clear(); _textUvs.Clear(); _textTris.Clear();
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
            _textMesh.Clear();
            _textMesh.SetVertices(_textVerts);
            _textMesh.SetColors(_textColors);
            _textMesh.SetUVs(0, _textUvs);
            _textMesh.SetTriangles(_textTris, 0, false);
            _textMesh.bounds = new Bounds(Vector3.zero, new Vector3(100000f, 100000f, 10f));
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

        /// <summary>Long lines are drawn in short pieces, so <see cref="Hush"/> can take out just a part of one.</summary>
        public bool ShortPieces;

        private void RawSegment(Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            if (ShortPieces && len > 30f)
            {
                int pieces = Mathf.CeilToInt(len / 24f);
                for (int p = 0; p < pieces; p++) RawSegment(a + d * ((float)p / pieces), a + d * ((float)(p + 1) / pieces), width, color);
                return;
            }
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

        /// <summary>
        /// Draws a line of text in the game font. Position is the baseline at the alignment point; height is the cap
        /// height. Glow is a faint halo (0 = none). Weight is kept for older call sites and no longer changes anything.
        /// </summary>
        public void Text(string text, Vector2 pos, float height, Color color, TextAlign align = TextAlign.Left, float glow = 0.6f, float weight = 0.13f)
        {
            if (string.IsNullOrEmpty(text) || height <= 0f) return;
            height = Mathf.Max(height, Mathf.Max(MinTextHeight, SdfFont.MinHeight));
            float scale = height / SdfFont.CapHeight;
            float width = SdfFont.Measure(text, height, KeepCase);
            float x = align == TextAlign.Left ? pos.x : align == TextAlign.Center ? pos.x - width * 0.5f : pos.x - width;
            if (Fade < 1f) color.a *= Fade;
            if (color.a <= 0.001f) return;
            if (TextLog != null)
            {
                Vector2 at = Apply(new Vector2(x, pos.y));
                TextLog.Add((text, new Rect(at.x, at.y, width * _scale, height * _scale), color.a));
            }

            // Snap the start of unrotated, unscaled text to a whole pixel so glyph edges line up with the screen.
            Vector2 shift = Vector2.zero;
            if (PixelSize > 0f && _sin == 0f && _cos == 1f)
            {
                Vector2 w0 = Apply(new Vector2(x, pos.y));
                Vector2 snapped = new Vector2(
                    Mathf.Round((w0.x - PixelOrigin.x) / PixelSize) * PixelSize + PixelOrigin.x,
                    Mathf.Round((w0.y - PixelOrigin.y) / PixelSize) * PixelSize + PixelOrigin.y);
                shift = snapped - w0;
            }

            float pad = SdfFont.Padding;
            foreach (char ch in text)
            {
                if (!SdfFont.TryGet(ch, out SdfFont.GlyphInfo g, KeepCase)) continue;
                if (g.Width > 0f && ch != ' ')
                {
                    float x0 = x + (g.BearingX - pad) * scale, x1 = x0 + (g.Width + 2f * pad) * scale;
                    float y1 = pos.y + (g.BearingY + pad) * scale, y0 = y1 - (g.Height + 2f * pad) * scale;
                    Rect uv = g.Uv;
                    int i = _textVerts.Count;
                    _textVerts.Add(Apply(new Vector2(x0, y0)) + shift);
                    _textVerts.Add(Apply(new Vector2(x1, y0)) + shift);
                    _textVerts.Add(Apply(new Vector2(x1, y1)) + shift);
                    _textVerts.Add(Apply(new Vector2(x0, y1)) + shift);
                    _textUvs.Add(new Vector4(uv.xMin, uv.yMin, glow, 0f));
                    _textUvs.Add(new Vector4(uv.xMax, uv.yMin, glow, 0f));
                    _textUvs.Add(new Vector4(uv.xMax, uv.yMax, glow, 0f));
                    _textUvs.Add(new Vector4(uv.xMin, uv.yMax, glow, 0f));
                    _textColors.Add(color); _textColors.Add(color); _textColors.Add(color); _textColors.Add(color);
                    _textTris.Add(i); _textTris.Add(i + 1); _textTris.Add(i + 2);
                    _textTris.Add(i); _textTris.Add(i + 2); _textTris.Add(i + 3);
                }
                x += g.Advance * scale;
            }
        }

        /// <summary>
        /// A solid, alpha-blended panel drawn in the text layer (after bloom), so it really hides what's behind it,
        /// unlike FillRect, which adds light. It covers text drawn before it this frame and sits under text drawn after.
        /// </summary>
        public void Backdrop(Vector2 min, Vector2 max, Color color)
        {
            if (Fade < 1f) color.a *= Fade;
            if (TextLog != null)
            {
                Vector2 lo = Apply(min), hi = Apply(max);
                TextLog.RemoveAll(t => t.rect.Overlaps(new Rect(lo, hi - lo)));
            }
            int i = _textVerts.Count;
            _textVerts.Add(Apply(min)); _textVerts.Add(Apply(new Vector2(max.x, min.y)));
            _textVerts.Add(Apply(max)); _textVerts.Add(Apply(new Vector2(min.x, max.y)));
            for (int k = 0; k < 4; k++) { _textUvs.Add(new Vector4(0f, 0f, 0f, 1f)); _textColors.Add(color); }
            _textTris.Add(i); _textTris.Add(i + 1); _textTris.Add(i + 2);
            _textTris.Add(i); _textTris.Add(i + 2); _textTris.Add(i + 3);
        }

        /// <summary>
        /// Dims everything already drawn inside a rectangle (0 = gone), so a panel of buttons can sit on top of it. Backdrop
        /// can't do that job: it would hide the buttons' own lines as well.
        /// </summary>
        public void Hush(Vector2 min, Vector2 max, float keep)
        {
            for (int i = 0; i < _verts.Count; i++)
            {
                Vector3 v = _verts[i];
                if (v.x < min.x || v.x > max.x || v.y < min.y || v.y > max.y) continue;
                Color c = _colors[i];
                c.a *= keep;
                _colors[i] = c;
            }
            for (int i = 0; i + 3 < _textVerts.Count; i += 4)
            {
                // A letter goes as a whole, also when only a part of it is inside.
                Vector3 lo = _textVerts[i], hi = _textVerts[i + 2];
                if (Mathf.Max(lo.x, hi.x) < min.x || Mathf.Min(lo.x, hi.x) > max.x || Mathf.Max(lo.y, hi.y) < min.y || Mathf.Min(lo.y, hi.y) > max.y) continue;
                for (int k = i; k < i + 4; k++) { Color c = _textColors[k]; c.a *= keep; _textColors[k] = c; }
            }
            TextLog?.RemoveAll(t => t.rect.Overlaps(new Rect(min, max - min)));
        }

        public static Vector2 Dir(float deg)
        {
            float r = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
        }
    }
}
