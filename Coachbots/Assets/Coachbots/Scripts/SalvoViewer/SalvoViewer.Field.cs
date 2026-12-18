using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>The battlefield: sky, layered hills, the destructible ground, cannons, shells and blasts.</summary>
    public sealed partial class SalvoViewer
    {
        private const int TicksPerSecond = 60;
        private const float TerrainStep = 4f;

        private SalvoMirror _shown;        // the mirror the effects below belong to
        private int _eventCursor;
        private float _tickClock;
        private readonly List<Fx> _fx = new List<Fx>();
        private readonly Dictionary<int, List<Vector2>> _trails = new Dictionary<int, List<Vector2>>();
        private readonly List<int> _trailGone = new List<int>();
        // Where the player's shells came down this volley (cleared when they fire again); true = left the map there.
        private readonly List<(Vector2 at, bool off)> _myImpacts = new List<(Vector2, bool)>();

        private enum FxKind { Blast, Puff, Flash, Text, Ring }

        private struct Fx
        {
            public FxKind Kind;
            public Vector2 At;
            public float Radius, Start, Life;
            public Color Color;
            public string Text;
        }

        private void ResetField()
        {
            _shown = null; _eventCursor = 0; _tickClock = 0f;
            _fx.Clear(); _trails.Clear();
            _myImpacts.Clear();
            ResetCamera();
        }

        private static Vector2 V(Vec2 v) => new Vector2(v.X, v.Y);

        // ------------------------------------------------------------ playback

        /// <summary>Replays the volley in flight at 60 ticks a second and turns its events into effects.</summary>
        private void StepPlayback()
        {
            SalvoMirror m = _game?.Mirror;
            if (m == null) return;
            if (m != _shown) { ResetField(); _shown = m; _eventCursor = m.Match.Events.Count; }
            // Volleys caught up on at once (a late join, a resync, a skip): their blasts are history.
            if (_game.JumpedTo > _eventCursor) { _eventCursor = _game.JumpedTo; _fx.Clear(); _trails.Clear(); _myImpacts.Clear(); _tickClock = 0f; }
            _tickClock += Time.unscaledDeltaTime;
            int steps = 0;
            while (_tickClock >= 1f / TicksPerSecond && steps < 8)
            {
                _tickClock -= 1f / TicksPerSecond;
                steps++;
                if (!m.Advance()) { _tickClock = 0f; break; }
                TrackShells(m.Match);
            }
            IReadOnlyList<SalvoEvent> ev = m.Match.Events;
            for (; _eventCursor < ev.Count; _eventCursor++) Effect(ev[_eventCursor], m.Match);
        }

        private void TrackShells(SalvoMatch match)
        {
            foreach (SalvoShell s in match.Shells)
            {
                if (!_trails.TryGetValue(s.Id, out List<Vector2> t)) _trails[s.Id] = t = new List<Vector2>();
                t.Add(V(s.Position));
                if (t.Count > 18) t.RemoveAt(0);
            }
            _trailGone.Clear();
            foreach (int id in _trails.Keys)
            {
                bool alive = false;
                foreach (SalvoShell s in match.Shells) if (s.Id == id) { alive = true; break; }
                if (!alive) _trailGone.Add(id);
            }
            foreach (int id in _trailGone) _trails.Remove(id);
        }

        private void Effect(SalvoEvent e, SalvoMatch match)
        {
            float now = Now;
            Vector2 at = V(e.Position);
            switch (e.Type)
            {
                case SalvoEventType.Blast:
                    PlayBlast(e.Value);
                    if (_game.Me >= 0 && e.Source == _game.Me) _myImpacts.Add((at, false));
                    _fx.Add(new Fx { Kind = FxKind.Blast, At = at, Radius = e.Value, Start = now, Life = 0.55f, Color = SalvoColors.Blast });
                    _fx.Add(new Fx { Kind = FxKind.Flash, At = at, Radius = e.Value * 0.6f, Start = now, Life = 0.18f, Color = SalvoColors.BlastCore });
                    break;
                case SalvoEventType.Mound:
                    Play(Sfx.Thud, 0.8f);
                    _fx.Add(new Fx { Kind = FxKind.Puff, At = at, Radius = e.Value, Start = now, Life = 0.7f, Color = SalvoColors.Dirt });
                    break;
                case SalvoEventType.Launched:
                    Play(Sfx.Launch, 0.7f);
                    if (_game.Me >= 0 && e.Cannon == _game.Me) _myImpacts.Clear();
                    _fx.Add(new Fx { Kind = FxKind.Flash, At = at, Radius = 9f, Start = now, Life = 0.15f, Color = SalvoColors.BlastCore });
                    break;
                case SalvoEventType.Smothered:
                    Play(Sfx.Thud, 0.6f);
                    _fx.Add(new Fx { Kind = FxKind.Puff, At = at, Radius = 16f, Start = now, Life = 0.6f, Color = SalvoColors.Dirt });
                    Float(match, e.Cannon, "SMOTHERED", SalvoColors.InkDim);
                    break;
                case SalvoEventType.Split:
                    Play(Sfx.Pop, 0.7f);
                    _fx.Add(new Fx { Kind = FxKind.Ring, At = at, Radius = 18f, Start = now, Life = 0.35f, Color = SalvoColors.Accent });
                    break;
                case SalvoEventType.Damage:
                    Float(match, e.Cannon, "-" + Mathf.CeilToInt(e.Value + e.Value2), SalvoColors.Bad);
                    break;
                case SalvoEventType.ShieldBroken:
                    Float(match, e.Cannon, "SHIELD DOWN", SalvoColors.Warn, 0.25f);
                    break;
                case SalvoEventType.Repaired:
                    Play(Sfx.Cash, 0.5f);
                    Float(match, e.Cannon, "+" + Mathf.RoundToInt(e.Value) + " REPAIRED", SalvoColors.Good);
                    break;
                case SalvoEventType.DugOut:
                case SalvoEventType.Digout:
                    Play(Sfx.Thud, 0.5f);
                    Float(match, e.Cannon, "DUG OUT", SalvoColors.Good);
                    break;
                case SalvoEventType.Buried:
                    Float(match, e.Cannon, "BURIED", SalvoColors.Warn);
                    break;
                case SalvoEventType.OffMap:
                    if (_game.Me >= 0 && e.Cannon == _game.Me) _myImpacts.Add((new Vector2(Mathf.Clamp(at.x, 24f, MapW - 24f), Mathf.Clamp(at.y, 60f, MapH - 60f)), true));
                    break;
                case SalvoEventType.CannonOut:
                    if (e.Cannon >= 0)
                    {
                        PlayBlast(200f);
                        Vector2 c = V(match.Cannons[e.Cannon].Centre);
                        _fx.Add(new Fx { Kind = FxKind.Blast, At = c, Radius = 46f, Start = now, Life = 0.9f, Color = SalvoColors.Of(e.Cannon) });
                        Float(match, e.Cannon, match.Cannons[e.Cannon].Name.ToUpperInvariant() + " IS OUT", SalvoColors.Of(e.Cannon), 0.3f);
                    }
                    break;
            }
        }

        private void Float(SalvoMatch match, int cannon, string text, Color color, float delay = 0f)
        {
            if (cannon < 0 || cannon >= match.Cannons.Count) return;
            Vector2 c = V(match.Cannons[cannon].Centre) + new Vector2(0f, 70f);
            int stacked = 0;
            foreach (Fx f in _fx) if (f.Kind == FxKind.Text && (f.At - c).sqrMagnitude < 400f && Now - f.Start < 0.5f) stacked++;
            _fx.Add(new Fx { Kind = FxKind.Text, At = c + new Vector2(0f, stacked * 26f), Start = Now + delay, Life = 1.6f, Color = color, Text = text });
        }

        // ------------------------------------------------------------ drawing

        private void DrawSky(NeonCanvas c, Rect view)
        {
            // Vertical gradient in bands: deep blue overhead to a warm glow at the horizon.
            const int bands = 40;
            float top = view.yMax, bottom = 0f;
            for (int i = 0; i < bands; i++)
            {
                float t0 = i / (float)bands, t1 = (i + 1) / (float)bands;
                float y0 = Mathf.Lerp(bottom, top, t0), y1 = Mathf.Lerp(bottom, top, t1);
                c.FillRect(new Vector2(view.xMin, y0), new Vector2(view.xMax, y1 + 0.5f), SkyAt(1f - (t0 + t1) * 0.5f));
            }
            c.FillCircle(new Vector2(MapW * 0.68f, 250f), 120f, NeonPalette.WithAlpha(SalvoColors.Sun, 0.85f), 48);
            c.FillCircle(new Vector2(MapW * 0.68f, 250f), 190f, NeonPalette.WithAlpha(SalvoColors.Sun, 0.12f), 48);
        }

        /// <summary>t = 0 at the top of the sky, 1 at the horizon.</summary>
        private static Color SkyAt(float t) =>
            t < 0.55f ? Color.Lerp(SalvoColors.SkyTop, SalvoColors.SkyMid, t / 0.55f) : Color.Lerp(SalvoColors.SkyMid, SalvoColors.SkyLow, (t - 0.55f) / 0.45f);

        /// <summary>Three far hill layers (decoration, from the round's seed), then the real ground with its crust.</summary>
        private void DrawLand(NeonCanvas c, SalvoMatch m, int seed)
        {
            var rng = new System.Random(seed);
            float[] baseH = { 470f, 380f, 300f };
            for (int layer = 0; layer < 3; layer++)
            {
                float p1 = (float)rng.NextDouble() * 6.28f, p2 = (float)rng.NextDouble() * 6.28f, p3 = (float)rng.NextDouble() * 6.28f;
                float amp = 120f - layer * 25f;
                float prevX = -20f, prevY = 0f;
                for (float x = -20f; x <= MapW + 40f; x += 24f)
                {
                    float y = baseH[layer] + amp * (0.55f * Mathf.Sin(x * 0.0021f + p1) + 0.3f * Mathf.Sin(x * 0.0057f + p2) + 0.15f * Mathf.Sin(x * 0.013f + p3));
                    if (x > -20f) Quad(c, prevX, prevY, x, y, 0f, SalvoColors.Hills[layer]);
                    prevX = x; prevY = y;
                }
            }
            SalvoTerrain t = m.Terrain;
            float last = t.HeightAt(0f);
            for (float x = TerrainStep; x <= MapW; x += TerrainStep)
            {
                float h = t.HeightAt(Mathf.Min(x, MapW - 0.01f));
                Quad(c, x - TerrainStep, last, x, h, 0f, SalvoColors.Ground);
                Quad(c, x - TerrainStep, last, x, h, -7f, SalvoColors.Crust, true);
                last = h;
            }
        }

        /// <summary>A column slice from the bottom (or a band of depth under the surface) up to a sloped top.</summary>
        private static void Quad(NeonCanvas c, float x0, float y0, float x1, float y1, float depth, Color color, bool band = false)
        {
            float b0 = band ? y0 + depth : 0f, b1 = band ? y1 + depth : 0f;
            c.FillPolygon(new[] { new Vector2(x0, b0), new Vector2(x1, b1), new Vector2(x1, y1), new Vector2(x0, y0) }, color);
        }

        /// <summary>A dome with its barrel at the given angle (0 right, 90 up).</summary>
        private void DrawCannon(NeonCanvas c, SalvoCannon cannon, int index, float angle, bool me)
        {
            Color col = cannon.Alive ? SalvoColors.Of(index) : SalvoColors.Dead;
            Vector2 baseAt = new Vector2(cannon.X, cannon.Y);
            const float r = 10f;
            Vector2 centre = baseAt + new Vector2(0f, r);
            Vector2 tip = centre + NeonCanvas.Dir(angle) * 20f;
            c.Line(centre, tip, 5f, NeonPalette.Scale(col, 0.8f), 0f);
            c.FillSector(baseAt + new Vector2(0f, 2f), r + 3f, 0f, 180f, col, col, 20);
            c.FillRect(baseAt + new Vector2(-r - 5f, -2f), baseAt + new Vector2(r + 5f, 4f), NeonPalette.Scale(col, 0.6f));
            if (cannon.Shield > 0f && cannon.Alive) c.Circle(centre, 24f, 2f, NeonPalette.WithAlpha(SalvoColors.Cannons[0], 0.55f), 0f, 36);
            if (me && cannon.Alive) c.FillCircle(baseAt + new Vector2(0f, -14f), 4f, SalvoColors.Ink, 12);
        }

        private void DrawShells(NeonCanvas c, SalvoMatch m)
        {
            foreach (KeyValuePair<int, List<Vector2>> kv in _trails)
            {
                List<Vector2> t = kv.Value;
                for (int i = 1; i < t.Count; i++)
                    c.Line(t[i - 1], t[i], 3f * i / t.Count + 0.5f, NeonPalette.WithAlpha(SalvoColors.Ink, 0.45f * i / t.Count), 0f);
            }
            foreach (SalvoShell s in m.Shells)
            {
                Color col = s.Item == SalvoItem.DirtBall ? SalvoColors.Dirt : SalvoColors.Of(s.Owner);
                float r = s.Item == SalvoItem.Nuke ? 7f : s.Item == SalvoItem.Heavy ? 5.5f : s.IsBomblet ? 3f : 4.5f;
                c.FillCircle(V(s.Position), r + 2f, SalvoColors.Panel, 14);
                c.FillCircle(V(s.Position), r, col, 14);
            }
        }

        private void DrawFx(NeonCanvas c)
        {
            float now = Now;
            for (int i = _fx.Count - 1; i >= 0; i--)
            {
                Fx f = _fx[i];
                float t = (now - f.Start) / f.Life;
                if (t >= 1f) { _fx.RemoveAt(i); continue; }
                if (t < 0f) continue;
                switch (f.Kind)
                {
                    case FxKind.Blast:
                        c.FillCircle(f.At, f.Radius * (0.4f + 0.7f * Mathf.Sqrt(t)), NeonPalette.WithAlpha(f.Color, 0.85f * (1f - t)), 32);
                        c.FillCircle(f.At, f.Radius * 0.5f * (1f - t), NeonPalette.WithAlpha(SalvoColors.BlastCore, 0.9f * (1f - t)), 24);
                        break;
                    case FxKind.Flash:
                        c.FillCircle(f.At, f.Radius * (1f + t), NeonPalette.WithAlpha(f.Color, 1f - t), 20);
                        break;
                    case FxKind.Puff:
                        for (int k = 0; k < 5; k++)
                        {
                            Vector2 o = NeonCanvas.Dir(30f + k * 30f) * f.Radius * 0.7f * t;
                            c.FillCircle(f.At + o, f.Radius * 0.35f * (1f - t * 0.5f), NeonPalette.WithAlpha(f.Color, 0.8f * (1f - t)), 14);
                        }
                        break;
                    case FxKind.Ring:
                        c.Circle(f.At, f.Radius * (0.5f + t), 3f, NeonPalette.WithAlpha(f.Color, 1f - t), 0f, 24);
                        break;
                    case FxKind.Text:
                        c.Text(f.Text, f.At + new Vector2(0f, 40f * t), 22f, NeonPalette.WithAlpha(f.Color, t < 0.7f ? 1f : (1f - t) / 0.3f), TextAlign.Center, 0f);
                        break;
                }
            }
        }

        /// <summary>Names, health and shield above each cannon; the player's aim beside their own.</summary>
        private void DrawCannonLabels(NeonCanvas c, SalvoMatch m)
        {
            SalvoStateInfo s = _game.State;
            for (int i = 0; i < m.Cannons.Count; i++)
            {
                SalvoCannon k = m.Cannons[i];
                Vector2 at = new Vector2(k.X, k.Y + 36f);
                Color col = k.Alive ? SalvoColors.Of(i) : SalvoColors.Dead;
                string name = Named(k.Name, i == _game.Me);
                c.Text(name, at + new Vector2(0f, 20f), 18f, col, TextAlign.Center, 0f);
                if (!k.Alive) continue;
                float w = 60f, frac = Mathf.Clamp01(k.Health / Mathf.Max(1f, k.MaxHealth));
                c.FillRect(at + new Vector2(-w * 0.5f - 2f, -2f), at + new Vector2(w * 0.5f + 2f, 8f), SalvoColors.Panel);
                c.FillRect(at + new Vector2(-w * 0.5f, 0f), at + new Vector2(-w * 0.5f + w * frac, 6f), frac > 0.35f ? SalvoColors.Good : SalvoColors.Bad);
                if (k.Shield > 0f)
                {
                    float sf = Mathf.Clamp01(k.Shield / Mathf.Max(1f, m.Config.HeavyShield));
                    c.FillRect(at + new Vector2(-w * 0.5f, 9f), at + new Vector2(-w * 0.5f + w * sf, 12f), SalvoColors.Cannons[0]);
                }
                if (i != _game.Me && i < s.Players.Length && s.Players[i].Ordered && s.Phase != SalvoRoomPhase.Flying)
                    c.Text("ORDERED", at + new Vector2(0f, 46f), 18f, SalvoColors.InkDim, TextAlign.Center, 0f);
                if (k.Buried) c.Text("BURIED", at + new Vector2(0f, -62f), 18f, SalvoColors.Warn, TextAlign.Center, 0f);
            }
        }

        /// <summary>The barrel angle drawn for a cannon: the player's own live aim, everyone else's last shot.</summary>
        private float BarrelAngle(SalvoMatch m, int i)
        {
            if (i == _game.Me && _game.State.Me >= 0) return _game.State.MyAngle;
            SalvoOrder o = m.Cannons[i].LastOrder;
            if (o.Fire && SalvoItems.IsShot(o.Item)) return o.Angle;
            float centre = MapW * 0.5f;
            return m.Cannons[i].X < centre ? 60f : 120f;
        }

        // ------------------------------------------------------------ aim preview

        /// <summary>
        /// The player's own aim as their gunner last set it, which only they see: a dashed arrow from the barrel (its length is the power) and a faint
        /// one for the last shot, plus crosses where that shot came down. No flight path: reading the landings is the game.
        /// </summary>
        private void DrawAimPreview(NeonCanvas c, SalvoMatch m)
        {
            SalvoStateInfo s = _game.State;
            int me = _game.Me;
            if (me < 0 || me >= m.Cannons.Count) return;
            SalvoCannon k = m.Cannons[me];
            Color col = SalvoColors.Of(me);
            bool aiming = k.Alive && s.Me >= 0 && (s.Phase == SalvoRoomPhase.Clock || s.Phase == SalvoRoomPhase.Grace);
            Vector2 centre = new Vector2(k.X, k.Y + 10f);
            if (aiming)
            {
                SalvoOrder last = k.LastOrder;
                if (last.Fire && SalvoItems.IsShot(last.Item) && (Mathf.Abs(last.Angle - s.MyAngle) > 0.05f || Mathf.Abs(last.Power - s.MyPower) > 0.05f))
                    AimArrow(c, centre, last.Angle, last.Power, NeonPalette.WithAlpha(SalvoColors.Ink, 0.35f), false);
                AimArrow(c, centre, s.MyAngle, s.MyPower, NeonPalette.WithAlpha(col, 0.9f), true);
                Vector2 end = centre + NeonCanvas.Dir(s.MyAngle) * (AimLength(s.MyPower) + 34f);
                c.Text($"{s.MyAngle:0} DEG  {s.MyPower:0}%", end + new Vector2(0f, 14f), 18f, SalvoColors.Ink, TextAlign.Center, 0f);
            }
            for (int i = 0; i < _myImpacts.Count; i++)
            {
                (Vector2 at, bool off) = _myImpacts[i];
                const float r = 9f;
                c.Line(at + new Vector2(-r, -r), at + new Vector2(r, r), 3f, col, 0f);
                c.Line(at + new Vector2(-r, r), at + new Vector2(r, -r), 3f, col, 0f);
                if (i == 0) c.Text(off ? "OFF THE MAP" : "YOUR LAST SHOT", at + new Vector2(0f, 18f), 18f, col, TextAlign.Center, 0f);
            }
        }

        private static float AimLength(float power) => 40f + Mathf.Clamp(power, 0f, 100f) * 1.4f;

        private static void AimArrow(NeonCanvas c, Vector2 centre, float angle, float power, Color col, bool head)
        {
            Vector2 d = NeonCanvas.Dir(angle);
            Vector2 a = centre + d * 24f, b = a + d * AimLength(power);
            float len = (b - a).magnitude;
            for (float t = 0f; t < len; t += 16f) c.Line(a + d * t, a + d * Mathf.Min(t + 10f, len), 3f, col, 0f);
            if (!head) return;
            Vector2 n = new Vector2(-d.y, d.x);
            c.FillPolygon(new[] { b + d * 14f, b + n * 7f, b - n * 7f }, col);
        }
    }
}
