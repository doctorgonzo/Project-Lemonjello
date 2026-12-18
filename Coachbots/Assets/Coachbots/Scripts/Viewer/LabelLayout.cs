using System.Collections.Generic;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Places the always-on text labels so they don't overlap each other, popup cards or HUD panels.
    /// Labels are queued during the frame with a preferred position and a priority, then Resolve()
    /// places them highest priority first, nudging each to the nearest free spot. A label keeps last
    /// frame's nudge while it's still free, so labels don't jitter.
    /// </summary>
    public sealed class LabelLayout
    {
        private struct Req
        {
            public string Key;
            public string Text;
            public Vector2 Pos;
            public Vector2 Anchor;
            public float Height;
            public Color Color;
            public TextAlign Align;
            public float Glow;
            public int Priority;
            public int Order;
        }

        public float Pad = 2.5f;
        public int MaxSteps = 7;
        /// <summary>Displacements beyond this many label heights get a leader line back to the anchor.</summary>
        public float LeaderAfter = 1.8f;

        private readonly List<Req> _reqs = new List<Req>();
        private readonly List<Rect> _placed = new List<Rect>();
        private readonly Dictionary<string, Vector2> _lastOffset = new Dictionary<string, Vector2>();
        private readonly HashSet<string> _seen = new HashSet<string>();
        private readonly List<Vector2> _candidates = new List<Vector2>(64);

        public void Clear() { _reqs.Clear(); _lastOffset.Clear(); }

        /// <summary>Queues a label. Key keeps its placement stable between frames (null for throwaway labels).</summary>
        public void Add(string key, string text, Vector2 pos, float height, Color color, TextAlign align, float glow, int priority, Vector2? anchor = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            _reqs.Add(new Req
            {
                Key = key, Text = text, Pos = pos, Anchor = anchor ?? pos, Height = StrokeFont.Size(height), Color = color,
                Align = align, Glow = glow, Priority = priority, Order = _reqs.Count,
            });
        }

        public void Resolve(NeonCanvas c, IList<Rect> obstacles, Rect bounds)
        {
            _placed.Clear();
            if (obstacles != null) _placed.AddRange(obstacles);
            _seen.Clear();
            _reqs.Sort((a, b) => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : a.Order.CompareTo(b.Order));

            foreach (Req r in _reqs)
            {
                float w = StrokeFont.Measure(r.Text, r.Height);
                float step = r.Height * 1.6f;

                _candidates.Clear();
                if (r.Key != null && _lastOffset.TryGetValue(r.Key, out Vector2 last)) _candidates.Add(last);
                _candidates.Add(Vector2.zero);
                for (int k = 1; k <= MaxSteps; k++)
                {
                    float d = k * step;
                    _candidates.Add(new Vector2(0f, d));
                    _candidates.Add(new Vector2(0f, -d));
                    _candidates.Add(new Vector2(d * 1.5f, d * 0.5f));
                    _candidates.Add(new Vector2(-d * 1.5f, d * 0.5f));
                    _candidates.Add(new Vector2(d * 1.5f, -d * 0.5f));
                    _candidates.Add(new Vector2(-d * 1.5f, -d * 0.5f));
                }

                Vector2 chosen = Vector2.zero;
                bool found = false;
                foreach (Vector2 off in _candidates)
                {
                    Rect rect = RectFor(r.Pos + off, w, r.Height, r.Align);
                    if (!Inside(bounds, rect) || Overlaps(rect)) continue;
                    chosen = off; found = true;
                    break;
                }

                // Nowhere free: stay put but dim, so the overlap reads as background.
                float alpha = found ? 1f : 0.45f;
                Vector2 pos = r.Pos + chosen;
                _placed.Add(RectFor(pos, w, r.Height, r.Align));
                if (r.Key != null) { _lastOffset[r.Key] = chosen; _seen.Add(r.Key); }

                if (chosen.magnitude > r.Height * LeaderAfter)
                {
                    Rect rect = RectFor(pos, w, r.Height, r.Align);
                    Vector2 near = new Vector2(Mathf.Clamp(r.Anchor.x, rect.xMin, rect.xMax), Mathf.Clamp(r.Anchor.y, rect.yMin, rect.yMax));
                    c.Line(r.Anchor, near, 0.8f, NeonPalette.WithAlpha(r.Color, 0.3f * r.Color.a), 0f);
                }
                c.Text(r.Text, pos, r.Height, NeonPalette.WithAlpha(r.Color, r.Color.a * alpha), r.Align, r.Glow);
            }

            // Forget placements for labels that went away.
            if (_lastOffset.Count > _seen.Count * 2 + 16)
            {
                var stale = new List<string>();
                foreach (string k in _lastOffset.Keys) if (!_seen.Contains(k)) stale.Add(k);
                foreach (string k in stale) _lastOffset.Remove(k);
            }
            _reqs.Clear();
        }

        private Rect RectFor(Vector2 pos, float w, float h, TextAlign align)
        {
            float x = align == TextAlign.Left ? pos.x : align == TextAlign.Center ? pos.x - w * 0.5f : pos.x - w;
            return new Rect(x - Pad, pos.y - h * 0.2f - Pad, w + Pad * 2f, h * 1.25f + Pad * 2f);
        }

        private bool Overlaps(Rect rect)
        {
            foreach (Rect p in _placed) if (p.Overlaps(rect)) return true;
            return false;
        }

        private static bool Inside(Rect bounds, Rect r) =>
            r.xMin >= bounds.xMin && r.xMax <= bounds.xMax && r.yMin >= bounds.yMin && r.yMax <= bounds.yMax;
    }
}
