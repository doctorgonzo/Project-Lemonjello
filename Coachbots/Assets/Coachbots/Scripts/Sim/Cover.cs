using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// One square piece of a cover block (designer 2026-12-16: cover "chips away in chunks"). Every shot that hits
    /// it is stopped and takes its weapon's damage off Health; at 0 the chunk is gone and no longer blocks anything.
    /// </summary>
    public sealed class CoverChunk
    {
        /// <summary>Position in Match.CoverChunks. Fixed for the whole match.</summary>
        public int Index;
        /// <summary>Which cover block (index into ArenaConfig.Cover) this chunk is part of.</summary>
        public int Block;
        public ArenaRect Rect;
        public float Health;
        public float MaxHealth;
        public bool Alive => Health > 0f;
    }

    /// <summary>
    /// All the cover of one match. Each block of the arena is cut into a grid of chunks (blocks in arena order;
    /// within a block row by row from the low-Y side, each row from the low-X side). Shots are tested against single
    /// chunks. Everything else (robots, line of sight, spawns, navigation) uses <see cref="Solid"/>: the live chunks
    /// of each block merged into as few rectangles as a simple sweep finds, so an untouched block is one rectangle
    /// with no seams.
    /// </summary>
    internal sealed class CoverField
    {
        private struct Block
        {
            public ArenaRect Rect;
            public int First, Cols, Rows, Live;
        }

        private readonly CoverChunk[] _chunks;
        private readonly Block[] _blocks;
        private readonly List<ArenaRect> _live = new List<ArenaRect>();

        public IReadOnlyList<CoverChunk> Chunks => _chunks;
        /// <summary>Rectangles of the chunks still standing. The same list object all match; it shrinks as chunks die.</summary>
        public IReadOnlyList<ArenaRect> Live { get; }
        /// <summary>The standing cover as merged rectangles (same area as <see cref="Live"/>).</summary>
        public ArenaRect[] Solid { get; private set; }
        /// <summary>
        /// For each corner of each <see cref="Solid"/> rectangle (4 per rectangle: low-low, high-low, high-high,
        /// low-high), a number that names that corner for the whole match: chunk index * 4 + corner.
        /// </summary>
        public int[] SolidCornerKeys { get; private set; }
        /// <summary>Goes up every time a chunk is destroyed (or a mirror copies in a different set of standing chunks).</summary>
        public int Version { get; private set; }
        public int BlockCount => _blocks.Length;
        public int Destroyed { get; private set; }

        public CoverField(ArenaConfig c)
        {
            float target = MathF.Max(8f, c.CoverChunkSize);
            _blocks = new Block[c.Cover.Count];
            var chunks = new List<CoverChunk>();
            for (int b = 0; b < _blocks.Length; b++)
            {
                ArenaRect r = c.Cover[b].ToRect();
                int cols = Pieces(r.MaxX - r.MinX, target), rows = Pieces(r.MaxY - r.MinY, target);
                _blocks[b] = new Block { Rect = r, First = chunks.Count, Cols = cols, Rows = rows, Live = cols * rows };
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < cols; x++)
                        chunks.Add(new CoverChunk
                        {
                            Index = chunks.Count, Block = b, Health = c.CoverChunkHealth, MaxHealth = c.CoverChunkHealth,
                            Rect = new ArenaRect(Edge(r.MinX, r.MaxX, x, cols), Edge(r.MinY, r.MaxY, y, rows), Edge(r.MinX, r.MaxX, x + 1, cols), Edge(r.MinY, r.MaxY, y + 1, rows)),
                        });
            }
            _chunks = chunks.ToArray();
            Live = _live.AsReadOnly();
            Rebuild();
            Version = 0;
        }

        /// <summary>How many chunks a side of this length is cut into: the count whose pieces come closest to the target size.</summary>
        private static int Pieces(float length, float target) => Math.Max(1, Math.Min(64, (int)MathF.Floor(length / target + 0.5f)));

        /// <summary>The i-th cut along a side. Neighbouring chunks share the exact same number, and the outer cuts are the block's own edges.</summary>
        private static float Edge(float min, float max, int i, int n) => i <= 0 ? min : i >= n ? max : min + (max - min) * i / n;

        /// <summary>
        /// The first standing chunk a shot from start along delta runs into, if it does so no later than
        /// <paramref name="bestT"/> (a fraction of delta, lowered to the hit). -1 if none.
        /// </summary>
        public int FirstHit(Vec2 start, Vec2 delta, ref float bestT)
        {
            int hit = -1;
            for (int b = 0; b < _blocks.Length; b++)
            {
                Block k = _blocks[b];
                if (k.Live == 0) continue;
                if (!Geometry.SegmentVsBox(start, delta, k.Rect.MinX, k.Rect.MinY, k.Rect.MaxX, k.Rect.MaxY, out float tb, out _) || tb > bestT) continue;
                int end = k.First + k.Cols * k.Rows;
                for (int i = k.First; i < end; i++)
                {
                    CoverChunk ch = _chunks[i];
                    if (!ch.Alive) continue;
                    ArenaRect r = ch.Rect;
                    if (!Geometry.SegmentVsBox(start, delta, r.MinX, r.MinY, r.MaxX, r.MaxY, out float t, out _)) continue;
                    if (t < bestT || (hit < 0 && t <= bestT)) { bestT = t; hit = i; }
                }
            }
            return hit;
        }

        /// <summary>Takes health off a chunk. Returns what it actually lost; <paramref name="destroyed"/> is true if that finished it.</summary>
        public float Damage(int chunk, float amount, out bool destroyed)
        {
            CoverChunk ch = _chunks[chunk];
            destroyed = false;
            if (!ch.Alive || !(amount > 0f)) return 0f;
            float dealt = MathF.Min(amount, ch.Health);
            ch.Health -= dealt;
            if (ch.Health < 1e-4f) ch.Health = 0f;
            if (!ch.Alive) { destroyed = true; Rebuild(); }
            return dealt;
        }

        /// <summary>True if standing cover sits on the straight line between two points.</summary>
        public bool Blocks(Vec2 from, Vec2 to)
        {
            Vec2 delta = to - from;
            foreach (ArenaRect box in Solid)
                if (Geometry.SegmentVsBox(from, delta, box.MinX, box.MinY, box.MaxX, box.MaxY, out float t, out _) && t < 1f) return true;
            return false;
        }

        /// <summary>True if the point is inside standing cover grown by <paramref name="margin"/> on every side.</summary>
        public bool Near(Vec2 p, float margin)
        {
            foreach (ArenaRect b in Solid)
                if (p.X > b.MinX - margin && p.X < b.MaxX + margin && p.Y > b.MinY - margin && p.Y < b.MaxY + margin) return true;
            return false;
        }

        /// <summary>A network mirror copies the server's chunk health in (one value per chunk, in order).</summary>
        public void SetHealth(float[] health)
        {
            bool changed = false;
            for (int i = 0; i < _chunks.Length && i < health.Length; i++)
            {
                CoverChunk ch = _chunks[i];
                bool was = ch.Alive;
                ch.Health = health[i];
                if (ch.Alive != was) changed = true;
            }
            if (changed) Rebuild();
        }

        /// <summary>Works out the standing chunks' list and the merged rectangles again.</summary>
        private void Rebuild()
        {
            _live.Clear();
            Destroyed = 0;
            var solid = new List<ArenaRect>();
            var keys = new List<int>();
            var open = new List<int>();     // rectangles that reached the previous row: first column, last column, index in solid
            var next = new List<int>();
            for (int b = 0; b < _blocks.Length; b++)
            {
                Block k = _blocks[b];
                int live = 0;
                open.Clear();
                for (int y = 0; y < k.Rows; y++)
                {
                    next.Clear();
                    int x = 0;
                    while (x < k.Cols)
                    {
                        if (!_chunks[k.First + y * k.Cols + x].Alive) { x++; continue; }
                        int x0 = x;
                        while (x < k.Cols && _chunks[k.First + y * k.Cols + x].Alive) { _live.Add(_chunks[k.First + y * k.Cols + x].Rect); live++; x++; }
                        int x1 = x - 1;
                        CoverChunk lo = _chunks[k.First + y * k.Cols + x0], hi = _chunks[k.First + y * k.Cols + x1];
                        int at = -1;
                        for (int o = 0; o < open.Count; o += 3) if (open[o] == x0 && open[o + 1] == x1) at = open[o + 2];
                        if (at >= 0)
                        {
                            // Same columns as the run below it: one taller rectangle. Its two high-Y corners move up.
                            ArenaRect r = solid[at];
                            solid[at] = new ArenaRect(r.MinX, r.MinY, r.MaxX, hi.Rect.MaxY);
                            keys[at * 4 + 2] = hi.Index * 4 + 2;
                            keys[at * 4 + 3] = lo.Index * 4 + 3;
                        }
                        else
                        {
                            at = solid.Count;
                            solid.Add(new ArenaRect(lo.Rect.MinX, lo.Rect.MinY, hi.Rect.MaxX, hi.Rect.MaxY));
                            keys.Add(lo.Index * 4); keys.Add(hi.Index * 4 + 1); keys.Add(hi.Index * 4 + 2); keys.Add(lo.Index * 4 + 3);
                        }
                        next.Add(x0); next.Add(x1); next.Add(at);
                    }
                    List<int> swap = open; open = next; next = swap;
                }
                k.Live = live;
                _blocks[b] = k;
                Destroyed += k.Cols * k.Rows - live;
            }
            Solid = solid.ToArray();
            SolidCornerKeys = keys.ToArray();
            Version++;
        }
    }
}
