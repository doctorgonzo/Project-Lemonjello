using System.Collections.Generic;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>One line of text on a popup card.</summary>
    public struct PopupLine
    {
        public string Text;
        public float Height;
        public Color Color;

        public PopupLine(string text, float height, Color color) { Text = text; Height = StrokeFont.Size(height); Color = color; }
    }

    /// <summary>
    /// A card in a robot's popup stack. Cards with the same key refresh in place instead of stacking
    /// (for example machine-gun hits on one part add up on one card).
    /// </summary>
    public sealed class Popup
    {
        public string Key;
        public int Owner;
        public int Priority;
        public Color Accent = Color.white;
        public bool Boxed;
        /// <summary>Health bar under the first line, 0..1; negative for none.</summary>
        public float Bar = -1f;
        public readonly List<PopupLine> Lines = new List<PopupLine>(4);

        // Running totals for cards that merge repeated hits.
        public float Sum;
        public int Count;
        public string Tag;

        // Timing, in match seconds.
        public float ShowAt;
        public float HideAt;
        public float Touched;

        // Layout, animated in real time.
        internal Vector2 Pos;
        internal float Tilt;
        internal bool Placed;
        internal Vector2 Size;
    }

    /// <summary>
    /// Stacks each robot's popups into a fanned column beside it, so nothing overlaps when robots fight up close.
    /// New cards are queued: each one fades in a little after the previous one, and cards fade out one at a time.
    /// The newest card sits in front at full brightness; older cards step back along the fan and dim.
    /// </summary>
    public sealed class PopupStack
    {
        // ---- tuning (provisional: look-and-feel values)
        public float Stagger = 0.14f;        // delay between cards appearing in one stack
        public float OutStagger = 0.12f;     // delay between cards fading out
        public float FadeIn = 0.14f;
        public float FadeOut = 0.32f;
        public float MaxQueueDelay = 0.45f;  // low-priority cards are dropped rather than queued longer than this
        public int MaxVisible = 5;
        public float Gap = 5f;
        public float FanStep = 9f;           // sideways shift per step back
        public float FanTiltDeg = 2.2f;      // rotation per step back
        public float SideOffset = 52f;       // gap from robot centre to the column's near edge
        /// <summary>Screen areas the column must not grow into (the corner schematic panels).</summary>
        public readonly List<Rect> Obstacles = new List<Rect>();
        /// <summary>Bounds of every card drawn in the last Draw call, for other layout to avoid.</summary>
        public readonly List<Rect> CardRects = new List<Rect>();
        public static readonly float[] DepthAlpha = { 1f, 0.55f, 0.38f, 0.27f, 0.2f };

        private readonly List<Popup> _all = new List<Popup>();
        private const int MaxOwners = 4;
        private readonly float[] _lastShow = new float[MaxOwners];
        private readonly float[] _lastHide = new float[MaxOwners];
        private readonly float[] _side = { 1f, -1f, 1f, -1f };
        private readonly List<Popup> _scratch = new List<Popup>();

        public void Clear()
        {
            _all.Clear();
            for (int i = 0; i < MaxOwners; i++) { _lastShow[i] = 0f; _lastHide[i] = 0f; _side[i] = i % 2 == 0 ? 1f : -1f; }
        }

        /// <summary>Finds a live card with this key, or null.</summary>
        public Popup Find(int owner, string key, float now)
        {
            if (key == null) return null;
            foreach (Popup p in _all)
                if (p.Owner == owner && p.Key == key && now < p.HideAt) return p;
            return null;
        }

        /// <summary>
        /// Gets the card for (owner, key) and keeps it up for at least <paramref name="hold"/> more seconds,
        /// or queues a new one. Returns null if a low-priority card was dropped because the stack is busy.
        /// The caller fills in or rewrites the lines.
        /// </summary>
        public Popup Push(int owner, string key, float hold, float now, int priority = 1)
        {
            Popup p = Find(owner, key, now);
            if (p != null)
            {
                p.HideAt = Mathf.Max(p.HideAt, now + hold);
                p.Touched = now;
                return p;
            }

            float showAt = Mathf.Max(now, _lastShow[owner] + Stagger);
            if (priority <= 0 && showAt - now > MaxQueueDelay) return null;
            _lastShow[owner] = showAt;
            float hideAt = Mathf.Max(showAt + FadeIn + hold, _lastHide[owner] + OutStagger);
            _lastHide[owner] = hideAt;

            p = new Popup { Key = key, Owner = owner, Priority = priority, ShowAt = showAt, HideAt = hideAt, Touched = showAt };
            _all.Add(p);
            return p;
        }

        /// <summary>Starts a card fading out now (still staggered behind any card already fading).</summary>
        public void Dismiss(int owner, string key, float now)
        {
            Popup p = Find(owner, key, now);
            if (p != null) p.HideAt = Mathf.Max(now, p.ShowAt);
        }

        // ------------------------------------------------------------ update + draw

        public void Draw(NeonCanvas c, float now, float realDt, Vector2[] robotPos, bool[] alive, Vector2 arenaSize)
        {
            _all.RemoveAll(p => now > p.HideAt + FadeOut);
            CardRects.Clear();

            for (int owner = 0; owner < Mathf.Min(MaxOwners, robotPos.Length); owner++)
            {
                _scratch.Clear();
                foreach (Popup p in _all) if (p.Owner == owner && now >= p.ShowAt) _scratch.Add(p);
                if (_scratch.Count == 0) continue;
                // Newest (most recently touched) in front.
                _scratch.Sort((a, b) => b.Touched.CompareTo(a.Touched));

                // The nearest other living robot: cards go on the far side from it.
                Vector2 me = robotPos[owner], other = me;
                bool otherAlive = false;
                float nearest = float.MaxValue;
                for (int j = 0; j < robotPos.Length; j++)
                {
                    if (j == owner || !alive[j]) continue;
                    float d = (robotPos[j] - me).sqrMagnitude;
                    if (d < nearest) { nearest = d; other = robotPos[j]; otherAlive = true; }
                }

                // Measure cards and the column they make.
                float maxW = 0f, totalH = 0f;
                for (int i = 0; i < _scratch.Count; i++)
                {
                    Popup p = _scratch[i];
                    p.Size = Measure(p);
                    if (i >= MaxVisible) continue;
                    maxW = Mathf.Max(maxW, p.Size.x + FanStep * i);
                    totalH += p.Size.y + Gap;
                }

                // Side: the column sits beside the robot, away from the opponent (with hysteresis so it doesn't flap).
                float dx = me.x - other.x;
                if (!otherAlive) _side[owner] = me.x < arenaSize.x * 0.5f ? 1f : -1f;
                else if (Mathf.Abs(dx) > 24f) _side[owner] = Mathf.Sign(dx);
                float side = _side[owner];
                if (side > 0f && me.x + SideOffset + maxW > arenaSize.x - 6f) side = -1f;
                else if (side < 0f && me.x - SideOffset - maxW < 6f) side = 1f;
                TextAlign align = side > 0f ? TextAlign.Left : TextAlign.Right;
                float colX = me.x + side * SideOffset;

                // Grow up from beside the robot unless the arena top or a corner panel is in the way.
                float colMin = side > 0f ? colX : colX - maxW, colMax = side > 0f ? colX + maxW : colX;
                float topLimit = arenaSize.y - 6f;
                foreach (Rect r in Obstacles)
                    if (colMax > r.xMin && colMin < r.xMax) topLimit = Mathf.Min(topLimit, r.yMin - 6f);
                float startUp = me.y - 12f;
                bool growDown = startUp + totalH > topLimit;
                float grow = growDown ? -1f : 1f;
                float start = growDown ? Mathf.Min(me.y + 12f, topLimit) : startUp;
                if (growDown && start - totalH < 6f) start = 6f + totalH;   // no room either way: keep it on screen

                float cursor = 0f;
                for (int slot = 0; slot < _scratch.Count; slot++)
                {
                    Popup p = _scratch[slot];
                    if (slot >= MaxVisible)
                    {
                        // Pushed off the back of the fan: let it go.
                        if (p.HideAt > now) p.HideAt = now;
                    }
                    int depth = Mathf.Min(slot, MaxVisible - 1);

                    // Card anchor: its alignment point on its bottom edge.
                    float y = growDown ? start - cursor - p.Size.y : start + cursor;
                    float x = colX + side * FanStep * depth;
                    Vector2 target = new Vector2(x, y);
                    float tilt = -side * FanTiltDeg * depth * grow;

                    if (!p.Placed) { p.Pos = target - new Vector2(0f, grow * 10f); p.Tilt = 0f; p.Placed = true; }
                    float k = 1f - Mathf.Exp(-14f * realDt);
                    p.Pos = Vector2.Lerp(p.Pos, target, k);
                    p.Tilt = Mathf.Lerp(p.Tilt, tilt, k);

                    cursor += p.Size.y + Gap;

                    float fadeIn = Mathf.Clamp01((now - p.ShowAt) / FadeIn);
                    float fadeOut = now <= p.HideAt ? 1f : 1f - Mathf.Clamp01((now - p.HideAt) / FadeOut);
                    float a = fadeIn * fadeOut * DepthAlpha[Mathf.Min(depth, DepthAlpha.Length - 1)];
                    if (slot >= MaxVisible) a *= 0.5f;
                    if (a <= 0.01f) continue;

                    if (slot == 0)
                    {
                        // Leader line from the robot to the front card.
                        Vector2 edge = new Vector2(p.Pos.x - side * 3f, p.Pos.y + p.Size.y * 0.5f);
                        Vector2 from = me + (edge - me).normalized * 34f;
                        c.Line(from, edge, 1f, NeonPalette.WithAlpha(p.Accent, 0.45f * a), 0.2f);
                    }
                    DrawCard(c, p, align, a);
                    if (a > 0.15f)
                        CardRects.Add(new Rect(align == TextAlign.Left ? p.Pos.x : p.Pos.x - p.Size.x, p.Pos.y, p.Size.x, p.Size.y));
                }
            }
        }

        private static Vector2 Measure(Popup p)
        {
            float w = 0f, h = 0f;
            foreach (PopupLine l in p.Lines)
            {
                w = Mathf.Max(w, StrokeFont.Measure(l.Text, l.Height));
                h += l.Height * 1.55f;
            }
            if (p.Bar >= 0f) { h += 8f; w = Mathf.Max(w, 120f); }
            if (p.Boxed) { w += 16f; h += 10f; }
            return new Vector2(w, h);
        }

        private static void DrawCard(NeonCanvas c, Popup p, TextAlign align, float a)
        {
            // Card local frame: origin at the alignment point on the bottom edge.
            c.PushTransform(p.Pos, p.Tilt);
            float left = align == TextAlign.Left ? 0f : align == TextAlign.Center ? -p.Size.x * 0.5f : -p.Size.x;
            float right = left + p.Size.x;
            float pad = p.Boxed ? 8f : 0f;
            float textX = align == TextAlign.Left ? left + pad : align == TextAlign.Center ? 0f : right - pad;

            if (p.Boxed)
            {
                c.FillRect(new Vector2(left, 0f), new Vector2(right, p.Size.y), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.55f * a));
                c.Rect(new Vector2(left, 0f), new Vector2(right, p.Size.y), 1.1f, NeonPalette.WithAlpha(p.Accent, 0.65f * a), 0.35f);
                // Accent tick on the side facing the robot.
                float tx = align == TextAlign.Right ? right : left;
                c.Line(new Vector2(tx, 2f), new Vector2(tx, p.Size.y - 2f), 2.4f, NeonPalette.WithAlpha(p.Accent, a), 0.8f);
            }

            float y = p.Size.y - (p.Boxed ? 5f : 0f);
            for (int i = 0; i < p.Lines.Count; i++)
            {
                PopupLine l = p.Lines[i];
                y -= l.Height * 1.25f;
                c.Text(l.Text, new Vector2(textX, y), l.Height, NeonPalette.WithAlpha(l.Color, l.Color.a * a), align, i == 0 ? 0.8f : 0.35f);
                y -= l.Height * 0.3f;
                if (i == 0 && p.Bar >= 0f)
                {
                    float bl = left + pad, br = right - pad;
                    Vector2 bMin = new Vector2(bl, y - 5f), bMax = new Vector2(br, y - 1f);
                    c.Rect(bMin, bMax, 0.8f, NeonPalette.WithAlpha(p.Accent, 0.5f * a), 0f);
                    c.FillRect(bMin, new Vector2(bl + (br - bl) * Mathf.Clamp01(p.Bar), bMax.y), NeonPalette.WithAlpha(p.Accent, a));
                    y -= 8f;
                }
            }
            c.PopTransform();
        }
    }
}
