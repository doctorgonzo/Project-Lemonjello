using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Destructible cover: drawn from the match's chunks. An intact block looks like one solid block
    /// (outline only around the live region); damaged chunks dim and crack; dead chunks are gone.
    /// The outline and hatch lines are cached and rebuilt only when a chunk dies or the match changes.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private struct CoverHatch { public int Chunk; public float X, Y0, Y1; }
        private struct CoverEdge { public bool Horizontal; public float C, Lo, Hi; }

        private const float CoverEps = 0.05f;
        private const float CoverHatchStep = 12f;
        private const int CrackPoints = 4;

        private Match _coverMatch;
        private int _coverAliveSig = -1;
        private readonly List<Vector4> _coverOutline = new List<Vector4>();
        private readonly List<CoverHatch> _coverHatch = new List<CoverHatch>();
        private readonly List<CoverEdge> _coverEdges = new List<CoverEdge>();
        private readonly List<Vector2> _coverSpans = new List<Vector2>();
        private readonly List<float> _coverBlockMinX = new List<float>();
        /// <summary>Two cracks per chunk, <see cref="CrackPoints"/> points each, fixed for the match.</summary>
        private Vector2[] _coverCracks = new Vector2[0];

        private void DrawCover()
        {
            IReadOnlyList<CoverChunk> chunks = _match.CoverChunks;
            if (chunks == null || chunks.Count == 0)
            {
                // No chunk data (should not happen): plain blocks, as before.
                foreach (ArenaRect c in _match.Cover)
                {
                    Vector2 min = new Vector2(c.MinX, c.MinY), max = new Vector2(c.MaxX, c.MaxY);
                    _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.Cover, 0.10f));
                    _canvas.Rect(min, max, 2.4f, NeonPalette.Cover, 1.2f);
                }
                return;
            }

            int n = chunks.Count, sig = n;
            for (int i = 0; i < n; i++) sig = unchecked(sig * 31 + (chunks[i].Alive ? 1 : 0));
            if (!ReferenceEquals(_coverMatch, _match) || _coverCracks.Length != n * 2 * CrackPoints)
            {
                _coverMatch = _match;
                _coverAliveSig = sig - 1;
                BuildCoverCracks(chunks);
            }
            if (sig != _coverAliveSig)
            {
                _coverAliveSig = sig;
                RebuildCoverOutline(chunks);
            }

            for (int i = 0; i < n; i++)
            {
                CoverChunk ch = chunks[i];
                if (!ch.Alive) continue;
                ArenaRect r = ch.Rect;
                _canvas.FillRect(new Vector2(r.MinX, r.MinY), new Vector2(r.MaxX, r.MaxY),
                    NeonPalette.WithAlpha(NeonPalette.Cover, 0.10f * Mathf.Lerp(0.3f, 1f, CoverFraction(ch))));
            }
            for (int i = 0; i < _coverHatch.Count; i++)
            {
                CoverHatch h = _coverHatch[i];
                float f = CoverFraction(chunks[h.Chunk]);
                _canvas.Line(new Vector2(h.X, h.Y0), new Vector2(h.X, h.Y1), 0.8f, NeonPalette.WithAlpha(NeonPalette.Cover, 0.18f * Mathf.Lerp(0.25f, 1f, f)), 0f);
            }
            for (int i = 0; i < _coverOutline.Count; i++)
            {
                Vector4 s = _coverOutline[i];
                _canvas.Line(new Vector2(s.x, s.y), new Vector2(s.z, s.w), 2.4f, NeonPalette.Cover, 1.2f);
            }
            Color crack = NeonPalette.WithAlpha(Color.Lerp(NeonPalette.Cover, NeonPalette.Bright, 0.5f), 0.85f);
            for (int i = 0; i < n; i++)
            {
                CoverChunk ch = chunks[i];
                if (!ch.Alive) continue;
                float f = CoverFraction(ch);
                if (f > 0.67f) continue;
                int cracks = f > 0.34f ? 1 : 2;
                for (int k = 0; k < cracks; k++)
                {
                    int o = (i * 2 + k) * CrackPoints;
                    for (int j = 0; j < CrackPoints - 1; j++)
                        _canvas.Line(_coverCracks[o + j], _coverCracks[o + j + 1], 1.3f, crack, 0.5f);
                }
            }
        }

        private static float CoverFraction(CoverChunk c) => c.MaxHealth > 0f ? Mathf.Clamp01(c.Health / c.MaxHealth) : 1f;

        /// <summary>A fixed 0..1 value for a chunk, so cracks never change from frame to frame.</summary>
        private static float CoverHash(int a, int b)
        {
            unchecked
            {
                uint x = (uint)(a * 73856093) ^ (uint)(b * 19349663);
                x ^= x >> 13; x *= 0x5bd1e995u; x ^= x >> 15;
                return (x & 0xFFFFFFu) / 16777216f;
            }
        }

        private void BuildCoverCracks(IReadOnlyList<CoverChunk> chunks)
        {
            int n = chunks.Count;
            _coverCracks = new Vector2[n * 2 * CrackPoints];
            for (int i = 0; i < n; i++)
            {
                ArenaRect r = chunks[i].Rect;
                float w = r.MaxX - r.MinX, h = r.MaxY - r.MinY;
                int side0 = (int)(CoverHash(i, 1) * 4f) & 3;
                int side1 = (side0 + 1 + ((int)(CoverHash(i, 2) * 3f) % 3)) & 3;
                for (int k = 0; k < 2; k++)
                {
                    int side = k == 0 ? side0 : side1;
                    float t = 0.25f + 0.5f * CoverHash(i, 10 + k);
                    // Start on an edge, end somewhere past the middle, in 0..1 chunk space.
                    Vector2 a = side == 0 ? new Vector2(t, 0f) : side == 1 ? new Vector2(1f, t) : side == 2 ? new Vector2(t, 1f) : new Vector2(0f, t);
                    Vector2 b = new Vector2(0.3f + 0.4f * CoverHash(i, 20 + k), 0.3f + 0.4f * CoverHash(i, 30 + k));
                    b = a + (b - a) * (k == 0 ? 1.25f : 1f);
                    b.x = Mathf.Clamp(b.x, 0.12f, 0.88f); b.y = Mathf.Clamp(b.y, 0.12f, 0.88f);
                    Vector2 d = b - a;
                    Vector2 perp = new Vector2(-d.y, d.x);
                    int o = (i * 2 + k) * CrackPoints;
                    for (int j = 0; j < CrackPoints; j++)
                    {
                        float u = j / (float)(CrackPoints - 1);
                        Vector2 p = a + d * u;
                        if (j > 0 && j < CrackPoints - 1) p += perp * ((CoverHash(i, 40 + k * 8 + j) - 0.5f) * 0.5f);
                        p.x = Mathf.Clamp(p.x, 0.06f, 0.94f); p.y = Mathf.Clamp(p.y, 0.06f, 0.94f);
                        if (j == 0) p = a;
                        _coverCracks[o + j] = new Vector2(r.MinX + p.x * w, r.MinY + p.y * h);
                    }
                }
            }
        }

        /// <summary>Is there a live chunk of the same block touching chunk <paramref name="i"/> above (or below) at this x?</summary>
        private static bool CoverNeighbourAt(IReadOnlyList<CoverChunk> chunks, int i, bool above, float x)
        {
            CoverChunk c = chunks[i];
            float y = above ? c.Rect.MaxY : c.Rect.MinY;
            for (int j = 0; j < chunks.Count; j++)
            {
                CoverChunk o = chunks[j];
                if (j == i || !o.Alive || o.Block != c.Block) continue;
                if (Mathf.Abs((above ? o.Rect.MinY : o.Rect.MaxY) - y) > CoverEps) continue;
                if (x >= o.Rect.MinX - CoverEps && x <= o.Rect.MaxX + CoverEps) return true;
            }
            return false;
        }

        /// <summary>Adds the parts of one chunk side that no live neighbour of the same block covers.</summary>
        private void AddExposedEdges(IReadOnlyList<CoverChunk> chunks, int i, int side)
        {
            ArenaRect r = chunks[i].Rect;
            bool horizontal = side == 0 || side == 2; // 0 bottom, 1 right, 2 top, 3 left
            float c = side == 0 ? r.MinY : side == 1 ? r.MaxX : side == 2 ? r.MaxY : r.MinX;
            float lo = horizontal ? r.MinX : r.MinY, hi = horizontal ? r.MaxX : r.MaxY;
            _coverSpans.Clear();
            for (int j = 0; j < chunks.Count; j++)
            {
                CoverChunk o = chunks[j];
                if (j == i || !o.Alive || o.Block != chunks[i].Block) continue;
                float oc = side == 0 ? o.Rect.MaxY : side == 1 ? o.Rect.MinX : side == 2 ? o.Rect.MinY : o.Rect.MaxX;
                if (Mathf.Abs(oc - c) > CoverEps) continue;
                float olo = horizontal ? o.Rect.MinX : o.Rect.MinY, ohi = horizontal ? o.Rect.MaxX : o.Rect.MaxY;
                if (ohi <= lo + CoverEps || olo >= hi - CoverEps) continue;
                _coverSpans.Add(new Vector2(olo, ohi));
            }
            float cursor = lo;
            while (cursor < hi - CoverEps)
            {
                // Skip past any neighbour covering the cursor; otherwise the edge is bare up to the next neighbour.
                float covered = cursor, next = hi;
                for (int s = 0; s < _coverSpans.Count; s++)
                {
                    Vector2 sp = _coverSpans[s];
                    if (sp.x <= cursor + CoverEps) { if (sp.y > covered) covered = sp.y; }
                    else if (sp.x < next) next = sp.x;
                }
                if (covered > cursor + CoverEps) { cursor = covered; continue; }
                _coverEdges.Add(new CoverEdge { Horizontal = horizontal, C = c, Lo = cursor, Hi = next });
                cursor = next;
            }
        }

        private void RebuildCoverOutline(IReadOnlyList<CoverChunk> chunks)
        {
            int n = chunks.Count;
            _coverOutline.Clear();
            _coverHatch.Clear();
            _coverEdges.Clear();
            _coverBlockMinX.Clear();

            // Hatch lines keep the spacing of the original block, so they need its left edge (dead chunks included).
            for (int i = 0; i < n; i++)
            {
                int b = Mathf.Max(0, chunks[i].Block);
                while (_coverBlockMinX.Count <= b) _coverBlockMinX.Add(float.MaxValue);
                if (chunks[i].Rect.MinX < _coverBlockMinX[b]) _coverBlockMinX[b] = chunks[i].Rect.MinX;
            }

            for (int i = 0; i < n; i++)
            {
                CoverChunk ch = chunks[i];
                if (!ch.Alive) continue;
                for (int side = 0; side < 4; side++) AddExposedEdges(chunks, i, side);

                ArenaRect r = ch.Rect;
                float x0 = _coverBlockMinX[Mathf.Max(0, ch.Block)];
                int k = Mathf.Max(1, Mathf.CeilToInt((r.MinX - CoverEps - x0) / CoverHatchStep));
                for (float x = x0 + k * CoverHatchStep; x < r.MaxX - CoverEps; x += CoverHatchStep)
                {
                    if (x < r.MinX + CoverEps && !CoverSharesLeftEdge(chunks, i)) continue; // would sit on the outline
                    float y0 = r.MinY + (CoverNeighbourAt(chunks, i, false, x) ? 0f : 4f);
                    float y1 = r.MaxY - (CoverNeighbourAt(chunks, i, true, x) ? 0f : 4f);
                    if (y1 > y0) _coverHatch.Add(new CoverHatch { Chunk = i, X = x, Y0 = y0, Y1 = y1 });
                }
            }

            // Join edges that lie on one line into single long segments.
            _coverEdges.Sort((a, b) =>
            {
                if (a.Horizontal != b.Horizontal) return a.Horizontal ? -1 : 1;
                if (Mathf.Abs(a.C - b.C) > CoverEps) return a.C.CompareTo(b.C);
                return a.Lo.CompareTo(b.Lo);
            });
            for (int i = 0; i < _coverEdges.Count; i++)
            {
                CoverEdge e = _coverEdges[i];
                while (i + 1 < _coverEdges.Count)
                {
                    CoverEdge nx = _coverEdges[i + 1];
                    if (nx.Horizontal != e.Horizontal || Mathf.Abs(nx.C - e.C) > CoverEps || nx.Lo > e.Hi + CoverEps) break;
                    if (nx.Hi > e.Hi) e.Hi = nx.Hi;
                    i++;
                }
                _coverOutline.Add(e.Horizontal ? new Vector4(e.Lo, e.C, e.Hi, e.C) : new Vector4(e.C, e.Lo, e.C, e.Hi));
            }
        }

        /// <summary>Does a live chunk of the same block sit directly to the left of this one?</summary>
        private static bool CoverSharesLeftEdge(IReadOnlyList<CoverChunk> chunks, int i)
        {
            CoverChunk c = chunks[i];
            for (int j = 0; j < chunks.Count; j++)
            {
                CoverChunk o = chunks[j];
                if (j == i || !o.Alive || o.Block != c.Block) continue;
                if (Mathf.Abs(o.Rect.MaxX - c.Rect.MinX) <= CoverEps && o.Rect.MaxY > c.Rect.MinY + CoverEps && o.Rect.MinY < c.Rect.MaxY - CoverEps) return true;
            }
            return false;
        }

        /// <summary>Sparks where a shot chips cover.</summary>
        private void EmitCoverHit(SimEvent e, Vector2 p)
        {
            float back = e.Robot >= 0 && e.Robot < _match.Robots.Count ? Angle(p, V(_match.Robots[e.Robot].Position)) : Random.Range(0f, 360f);
            if (e.Weapon == WeaponType.MainGun)
            {
                _particles.HitSparks(p, back, 10, 300f, NeonPalette.Spark);
                _particles.ArmorFlakes(p, back, 3, NeonPalette.Cover);
            }
            else
            {
                _particles.HitSparks(p, back, 2, 200f, NeonPalette.Spark);
            }
        }

        /// <summary>Debris where a chunk of cover breaks apart.</summary>
        private void EmitCoverDestroyed(SimEvent e, Vector2 p)
        {
            float size = 30f;
            IReadOnlyList<CoverChunk> chunks = _match.CoverChunks;
            int index = Mathf.RoundToInt(e.Value2);
            if (chunks != null && index >= 0 && index < chunks.Count)
            {
                ArenaRect r = chunks[index].Rect;
                size = Mathf.Max(r.MaxX - r.MinX, r.MaxY - r.MinY);
            }
            _particles.CoverDebris(p, size, NeonPalette.Cover);
        }
    }
}
