using System;

namespace Coachbots.Salvo
{
    /// <summary>
    /// The landscape as a column height map: one column per unit of width, each holding the ground height. A height map
    /// has no overhangs, so dirt above a crater falls into it straight away.
    /// </summary>
    public sealed class SalvoTerrain
    {
        private readonly float[] _h;

        public SalvoTerrain(float[] heights) { _h = (float[])heights.Clone(); }

        public int Width => _h.Length;
        public float this[int column] => _h[column];

        /// <summary>A copy of every column's height.</summary>
        public float[] ToArray() => (float[])_h.Clone();

        /// <summary>Ground height under x (clamped to the map).</summary>
        public float HeightAt(float x)
        {
            int i = (int)MathF.Floor(x);
            if (i < 0) i = 0; else if (i >= _h.Length) i = _h.Length - 1;
            return _h[i];
        }

        /// <summary>Removes the dirt inside a circle; dirt above it drops down. Returns true if any column changed.</summary>
        public bool DigCrater(float cx, float cy, float r)
        {
            bool changed = false;
            ForColumns(cx, r, (i, dy) =>
            {
                float bottom = cy - dy, top = cy + dy;
                float h = _h[i];
                if (h <= bottom) return;
                float removed = MathF.Min(h, top) - bottom;
                float nh = MathF.Max(0f, h - removed);
                if (nh != h) { _h[i] = nh; changed = true; }
            });
            return changed;
        }

        /// <summary>Adds a circle of dirt; the part above the ground piles onto each column. Returns true if any column changed.</summary>
        public bool AddMound(float cx, float cy, float r, float maxHeight)
        {
            bool changed = false;
            ForColumns(cx, r, (i, dy) =>
            {
                float bottom = cy - dy, top = cy + dy;
                float h = _h[i];
                float added = top - MathF.Max(h, bottom);
                if (added <= 0f) return;
                _h[i] = MathF.Min(maxHeight, h + added);
                changed = true;
            });
            return changed;
        }

        /// <summary>Raises every column from x0 to x1 (exclusive) to at least the given top.</summary>
        public void RaiseTo(float x0, float x1, float top)
        {
            int a = Math.Max(0, (int)MathF.Floor(x0)), b = Math.Min(_h.Length, (int)MathF.Ceiling(x1));
            for (int i = a; i < b; i++) if (_h[i] < top) _h[i] = top;
        }

        /// <summary>Lowers every column within r of x to at most the given height.</summary>
        public bool LowerTo(float x, float r, float height)
        {
            bool changed = false;
            int a = Math.Max(0, (int)MathF.Floor(x - r)), b = Math.Min(_h.Length - 1, (int)MathF.Ceiling(x + r));
            for (int i = a; i <= b; i++)
                if (MathF.Abs(i + 0.5f - x) <= r && _h[i] > height) { _h[i] = height; changed = true; }
            return changed;
        }

        /// <summary>Takes up to the given depth of dirt off every column within r of x, never below the floor.</summary>
        public bool LowerBy(float x, float r, float depth, float floor)
        {
            bool changed = false;
            int a = Math.Max(0, (int)MathF.Floor(x - r)), b = Math.Min(_h.Length - 1, (int)MathF.Ceiling(x + r));
            for (int i = a; i <= b; i++)
                if (depth > 0f && MathF.Abs(i + 0.5f - x) <= r && _h[i] > floor) { _h[i] = MathF.Max(floor, _h[i] - depth); changed = true; }
            return changed;
        }

        /// <summary>Levels the columns within halfWidth of x to their average height.</summary>
        internal void Flatten(float x, float halfWidth)
        {
            int a = Math.Max(0, (int)MathF.Floor(x - halfWidth)), b = Math.Min(_h.Length - 1, (int)MathF.Ceiling(x + halfWidth));
            float sum = 0f;
            for (int i = a; i <= b; i++) sum += _h[i];
            float avg = sum / (b - a + 1);
            for (int i = a; i <= b; i++) _h[i] = avg;
        }

        private void ForColumns(float cx, float r, Action<int, float> f)
        {
            int a = Math.Max(0, (int)MathF.Floor(cx - r)), b = Math.Min(_h.Length - 1, (int)MathF.Ceiling(cx + r));
            for (int i = a; i <= b; i++)
            {
                float dx = i + 0.5f - cx;
                float d2 = r * r - dx * dx;
                if (d2 <= 0f) continue;
                f(i, MathF.Sqrt(d2));
            }
        }

        /// <summary>A seeded hilly landscape: four layered waves of decreasing size, clamped to the configured range.</summary>
        public static float[] Generate(SalvoConfig cfg, SalvoRandom rng)
        {
            float[] amp = { cfg.HillAmplitude1, cfg.HillAmplitude2, cfg.HillAmplitude3, cfg.HillAmplitude4 };
            // Cycles across the map for each wave: broad ridges, hills, bumps, ripples.
            float[] fMin = { 0.8f, 2f, 5f, 11f }, fMax = { 2f, 4.5f, 9f, 20f };
            var freq = new float[4]; var phase = new float[4]; var a = new float[4];
            for (int k = 0; k < 4; k++)
            {
                freq[k] = rng.Range(fMin[k], fMax[k]);
                phase[k] = rng.Range(0f, 2f * MathF.PI);
                a[k] = amp[k] * rng.Range(0.6f, 1f);
            }
            var h = new float[cfg.MapWidth];
            for (int i = 0; i < h.Length; i++)
            {
                float t = (i + 0.5f) / h.Length * 2f * MathF.PI;
                float y = cfg.TerrainBase;
                for (int k = 0; k < 4; k++) y += a[k] * MathF.Sin(freq[k] * t + phase[k]);
                h[i] = MathF.Max(cfg.TerrainMin, MathF.Min(cfg.TerrainMax, y));
            }
            return h;
        }
    }
}
