using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The match setup screen: pick each robot and the arena, or leave any of them on RANDOM.
    /// Random picks are re-rolled from the seed every match, so replays (R) reproduce them.
    /// Keys: Up/Down or Tab move between columns, Left/Right change, Enter starts, Esc (in a match) comes back here.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed partial class ArenaViewer
    {
        /// <summary>A fresh brain for the bot at this library index (samples first, then AI-written versions).</summary>
        private IBot MakeBot(int index) => Library.Bots[index].Make();

        private readonly IReadOnlyList<ArenaLayout> _arenas = ArenaLayouts.All;
        private bool _inSetup = true;
        // Selections: 0 = RANDOM, otherwise catalog index + 1.
        private readonly int[] _botSel = { 0, 0 };
        private int _arenaSel;
        // What this match actually uses after random picks are resolved.
        private readonly int[] _botPicked = { 0, 1 };
        private int _arenaPicked;
        private int _focus = 4;   // 0 cyan robot, 1 arena, 2 magenta robot, 3 radar toggle, 4 start button, 5 format, 6 moving radar, 7 still radar
        private const int FocusCount = 8;
        /// <summary>Radar range multipliers for the next match (sliders on this screen), starting from the game's defaults.</summary>
        private float _radarMoving = new ArenaConfig().RadarMovingRangeMultiplier, _radarStill = new ArenaConfig().RadarStillRangeMultiplier;
        private const float MovingMin = 0.1f, MovingMax = 2f, StillMin = 0.5f, StillMax = 3f, SliderStep = 0.05f;
        private Rect _movingTrack, _stillTrack;
        private int _dragSlider = -1;
        /// <summary>Radar sees through cover (default) or is blocked by it.</summary>
        private bool _radarThroughCover = true;
        private Match _previewMatch;
        private readonly List<(Rect rect, Action action)> _hits = new List<(Rect, Action)>();

        private void EnterSetup()
        {
            _inSetup = true;
            _paused = false;
            _focus = 4;
            if (_previewMatch == null)
                _previewMatch = new Match(new ArenaConfig(), 0, new Skirmisher(), new Brawler(), "Preview", "Preview");
        }

        private void ResolvePicks(int matchSeed)
        {
            var rng = new System.Random(unchecked(matchSeed * 7919 + 13));
            for (int i = 0; i < 2; i++)
            {
                int roll = rng.Next(Library.Bots.Count);
                _botPicked[i] = _botSel[i] == 0 ? roll : _botSel[i] - 1;
            }
            int arenaRoll = rng.Next(_arenas.Count);
            _arenaPicked = _arenaSel == 0 ? arenaRoll : _arenaSel - 1;
        }

        private void Change(int column, int delta)
        {
            if (column == 3) _radarThroughCover = !_radarThroughCover;
            else if (column == 5) CycleFormat(delta);
            else if (column == 6) _radarMoving = Mathf.Clamp(Mathf.Round((_radarMoving + delta * SliderStep) / SliderStep) * SliderStep, MovingMin, MovingMax);
            else if (column == 7) _radarStill = Mathf.Clamp(Mathf.Round((_radarStill + delta * SliderStep) / SliderStep) * SliderStep, StillMin, StillMax);
            else if (column == 1) _arenaSel = Wrap(_arenaSel + delta, _arenas.Count + 1);
            else if (column == 0 || column == 2)
            {
                int side = column == 0 ? 0 : 1;
                _botSel[side] = Wrap(_botSel[side] + delta, Library.Bots.Count + 1);
            }
        }

        private static int Wrap(int v, int n) => ((v % n) + n) % n;

        private void UpdateSetup()
        {
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                if (k.tabKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame) _focus = Wrap(_focus + 1, FocusCount);
                if (k.upArrowKey.wasPressedThisFrame) _focus = Wrap(_focus - 1, FocusCount);
                if (k.leftArrowKey.wasPressedThisFrame) Change(_focus, -1);
                if (k.rightArrowKey.wasPressedThisFrame) Change(_focus, 1);
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) { StartFromSetup(); return; }
                if (k.escapeKey.wasPressedThisFrame && _match != null) { _inSetup = false; return; }
            }

            Mouse m = Mouse.current;
            if (m != null)
            {
                // Sliders: click or drag anywhere on the track.
                Vector2 at = _cam.ScreenToWorldPoint(m.position.ReadValue());
                if (m.leftButton.wasPressedThisFrame)
                {
                    if (Grow(_movingTrack).Contains(at)) _dragSlider = 6;
                    else if (Grow(_stillTrack).Contains(at)) _dragSlider = 7;
                }
                if (!m.leftButton.isPressed) _dragSlider = -1;
                if (_dragSlider >= 0)
                {
                    _focus = _dragSlider;
                    Rect t = _dragSlider == 6 ? _movingTrack : _stillTrack;
                    float f = Mathf.Clamp01((at.x - t.xMin) / t.width);
                    float v = _dragSlider == 6 ? Mathf.Lerp(MovingMin, MovingMax, f) : Mathf.Lerp(StillMin, StillMax, f);
                    v = Mathf.Round(v / SliderStep) * SliderStep;
                    if (_dragSlider == 6) _radarMoving = v; else _radarStill = v;
                    return;
                }
            }
            if (m != null && m.leftButton.wasPressedThisFrame)
            {
                Vector2 world = _cam.ScreenToWorldPoint(m.position.ReadValue());
                // Smallest targets first (arrows sit inside panels).
                foreach ((Rect rect, Action action) in _hits)
                {
                    if (!rect.Contains(world)) continue;
                    action();
                    break;
                }
            }
        }

        // ------------------------------------------------------------ drawing

        private void DrawSetup()
        {
            _hits.Clear();
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;

            for (float x = 100f; x < w; x += 100f) _canvas.Line(new Vector2(x, 0f), new Vector2(x, h), 1f, NeonPalette.GridMinor, 0f);
            for (float y = 100f; y < h; y += 100f) _canvas.Line(new Vector2(0f, y), new Vector2(w, y), 1f, NeonPalette.GridMinor, 0f);
            _canvas.Rect(Vector2.zero, new Vector2(w, h), 2.5f, NeonPalette.Border, 1f);

            _canvas.Text("MATCH SETUP", new Vector2(w * 0.5f, 830f), 30f, NeonPalette.Bright, TextAlign.Center, 1.2f);
            _canvas.Text("PICK EACH ROBOT AND THE ARENA, OR LEAVE THEM ON RANDOM", new Vector2(w * 0.5f, 800f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            DrawRobotColumn(0, new Rect(60f, 230f, 420f, 530f));
            DrawArenaColumn(new Rect(530f, 230f, 540f, 530f));
            DrawRobotColumn(1, new Rect(1120f, 230f, 420f, 530f));

            // Start button.
            Rect start = new Rect(w * 0.5f - 160f, 120f, 320f, 64f);
            // Radar rule toggle.
            Rect toggle = new Rect(w * 0.5f - 390f, 196f, 380f, 26f);
            Rect format = new Rect(w * 0.5f + 10f, 196f, 380f, 26f);
            DrawFormatToggle(format, _focus == 5);
            _hits.Add((format, () => { _focus = 5; Change(5, 1); }));
            bool tf = _focus == 3;
            Color tc = _radarThroughCover ? NeonPalette.Teams[0] : NeonPalette.Amber;
            _canvas.Rect(toggle.min, toggle.max, tf ? 1.8f : 1f, NeonPalette.WithAlpha(tc, tf ? 0.9f : 0.35f), tf ? 0.8f : 0.2f);
            _canvas.Text($"RADAR THROUGH COVER:  {(_radarThroughCover ? "ON" : "OFF")}", new Vector2(toggle.center.x, toggle.yMin + 8f), 10f, tc, TextAlign.Center, tf ? 0.8f : 0.3f);
            _hits.Add((toggle, () => { _focus = 3; Change(3, 1); }));

            // Radar range sliders either side of the start button.
            _movingTrack = DrawSlider(6, new Rect(70f, 128f, 440f, 48f), "MOVING RADAR RANGE", _radarMoving, MovingMin, MovingMax, new ArenaConfig().RadarMovingRangeMultiplier);
            _stillTrack = DrawSlider(7, new Rect(w - 510f, 128f, 440f, 48f), "STILL RADAR RANGE", _radarStill, StillMin, StillMax, new ArenaConfig().RadarStillRangeMultiplier);

            bool f = _focus == 4;
            float pulse = f ? 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 4f) : 0.55f;
            _canvas.FillRect(start.min, start.max, NeonPalette.WithAlpha(NeonPalette.Bright, f ? 0.10f : 0.04f));
            _canvas.Rect(start.min, start.max, f ? 2.4f : 1.4f, NeonPalette.WithAlpha(NeonPalette.Bright, pulse), f ? 1.4f : 0.4f);
            _canvas.Text(_seriesBestOf > 1 ? "START SERIES" : "START MATCH", new Vector2(start.center.x, start.center.y - 9f), 18f, NeonPalette.WithAlpha(NeonPalette.Bright, pulse + 0.2f), TextAlign.Center, f ? 1.2f : 0.5f);
            _hits.Add((start, StartFromSetup));

            _canvas.Text($"SEED {seed}", new Vector2(w * 0.5f, 92f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            _canvas.Text("UP/DOWN OR TAB CHOOSE  ·  LEFT/RIGHT CHANGE  ·  ENTER START  ·  CLICKING WORKS TOO", new Vector2(w * 0.5f, 40f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            if (_match != null) _canvas.Text("ESC  BACK TO MATCH", new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
        }

        private static Rect Grow(Rect r) => new Rect(r.xMin - 10f, r.yMin - 14f, r.width + 20f, r.height + 28f);

        /// <summary>A radar range slider: label and value above, a track with a knob and a tick at the default. Returns the track rect.</summary>
        private Rect DrawSlider(int column, Rect r, string label, float value, float min, float max, float def)
        {
            bool focused = _focus == column;
            Color c = NeonPalette.Teams[0];
            float units = value * new ArenaConfig().RadarRange;
            _canvas.Text($"{label}:  {value * 100f:0}%  ({units:0} U)", new Vector2(r.center.x, r.yMax - 12f), 10f, focused ? NeonPalette.Bright : c, TextAlign.Center, focused ? 0.8f : 0.3f);
            Rect track = new Rect(r.xMin + 30f, r.yMin + 10f, r.width - 60f, 6f);
            _canvas.FillRect(track.min, track.max, NeonPalette.WithAlpha(c, 0.15f));
            _canvas.Rect(track.min, track.max, focused ? 1.6f : 1f, NeonPalette.WithAlpha(c, focused ? 0.9f : 0.45f), focused ? 0.7f : 0.2f);
            float fd = Mathf.InverseLerp(min, max, def), fv = Mathf.InverseLerp(min, max, value);
            float dx = Mathf.Lerp(track.xMin, track.xMax, fd);
            _canvas.Line(new Vector2(dx, track.yMin - 6f), new Vector2(dx, track.yMax + 6f), 1f, NeonPalette.TextDim, 0.2f);
            Vector2 knob = new Vector2(Mathf.Lerp(track.xMin, track.xMax, fv), track.center.y);
            _canvas.FillCircle(knob, 8f, NeonPalette.WithAlpha(NeonPalette.Background, 1f));
            _canvas.Circle(knob, 8f, focused ? 2f : 1.4f, focused ? NeonPalette.Bright : c, focused ? 1.2f : 0.6f, 20);
            _canvas.Text("<", new Vector2(r.xMin + 10f, track.yMin - 4f), 12f, NeonPalette.WithAlpha(c, focused ? 1f : 0.5f), TextAlign.Center, 0.3f);
            _canvas.Text(">", new Vector2(r.xMax - 10f, track.yMin - 4f), 12f, NeonPalette.WithAlpha(c, focused ? 1f : 0.5f), TextAlign.Center, 0.3f);
            _hits.Insert(0, (new Rect(r.xMin, track.yMin - 14f, 22f, 30f), () => { _focus = column; Change(column, -1); }));
            _hits.Insert(0, (new Rect(r.xMax - 22f, track.yMin - 14f, 22f, 30f), () => { _focus = column; Change(column, 1); }));
            return track;
        }

        private void DrawColumnFrame(int column, Rect r, Color accent, string header, string choice, bool isRandom)
        {
            bool focused = _focus == column;
            _hits.Add((r, () => _focus = column));
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, focused ? 0.45f : 0.3f));
            _canvas.Rect(r.min, r.max, focused ? 2.2f : 1.2f, NeonPalette.WithAlpha(accent, focused ? 0.95f : 0.4f), focused ? 1f : 0.3f);
            _canvas.Text(header, new Vector2(r.center.x, r.yMax - 32f), 12f, accent, TextAlign.Center, 0.6f);

            // Choice row with arrows.
            float rowY = r.yMin + 120f;
            Color nameCol = isRandom ? NeonPalette.Bright : accent;
            _canvas.Text(choice, new Vector2(r.center.x, rowY), 18f, nameCol, TextAlign.Center, focused ? 1f : 0.6f);
            Rect left = new Rect(r.xMin + 14f, rowY - 14f, 44f, 46f), right = new Rect(r.xMax - 58f, rowY - 14f, 44f, 46f);
            Color arrow = NeonPalette.WithAlpha(accent, focused ? 1f : 0.5f);
            _canvas.Text("<", new Vector2(left.center.x, rowY), 20f, arrow, TextAlign.Center, focused ? 1f : 0.4f);
            _canvas.Text(">", new Vector2(right.center.x, rowY), 20f, arrow, TextAlign.Center, focused ? 1f : 0.4f);
            _hits.Insert(0, (left, () => { _focus = column; Change(column, -1); }));
            _hits.Insert(0, (right, () => { _focus = column; Change(column, 1); }));
        }

        private void DrawRobotColumn(int side, Rect r)
        {
            Color team = NeonPalette.Teams[side];
            int sel = _botSel[side];
            bool random = sel == 0;
            string choice = random ? "RANDOM" : Library.Bots[sel - 1].Name.ToUpperInvariant();
            int column = side == 0 ? 0 : 2;
            DrawColumnFrame(column, r, team, side == 0 ? "CYAN ROBOT" : "MAGENTA ROBOT", choice, random);

            Vector2 c = new Vector2(r.center.x, r.yMin + 330f);
            if (random)
            {
                DrawQuestionMark(c, team);
                _canvas.Text("PICKED AT MATCH START", new Vector2(r.center.x, r.yMin + 70f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            else
            {
                // Both previews face the middle of the screen, like they're squaring off.
                Robot preview = PreviewRobot(side, Library.Bots[sel - 1]);
                DrawRobot(preview, c, preview.Heading + Mathf.Sin(Time.unscaledTime * 0.8f + side) * 6f, 3.2f, team, true);
                DrawWrapped(Library.Bots[sel - 1].Blurb, new Vector2(r.center.x, r.yMin + 92f), r.width - 50f, 9f, NeonPalette.Text);
            }
        }

        private void DrawArenaColumn(Rect r)
        {
            bool random = _arenaSel == 0;
            ArenaLayout layout = random ? null : _arenas[_arenaSel - 1];
            string choice = random ? "RANDOM" : layout.Name.ToUpperInvariant();
            DrawColumnFrame(1, r, NeonPalette.Cover, "ARENA", choice, random);

            // Mini map, 1600 x 900 scaled to 480 x 270.
            const float s = 0.3f;
            Vector2 o = new Vector2(r.center.x - 240f, r.yMin + 190f);
            Vector2 size = new Vector2(1600f * s, 900f * s);
            _canvas.FillRect(o, o + size, NeonPalette.WithAlpha(NeonPalette.Background, 0.6f));
            for (float x = 100f; x < 1600f; x += 100f) _canvas.Line(o + new Vector2(x * s, 0f), o + new Vector2(x * s, size.y), 0.8f, NeonPalette.GridMajor, 0f);
            for (float y = 100f; y < 900f; y += 100f) _canvas.Line(o + new Vector2(0f, y * s), o + new Vector2(size.x, y * s), 0.8f, NeonPalette.GridMajor, 0f);
            _canvas.Rect(o, o + size, 1.6f, NeonPalette.Border, 0.6f);

            if (random)
            {
                DrawQuestionMark(o + size * 0.5f, NeonPalette.Cover);
                _canvas.Text($"PICKED AT MATCH START FROM {_arenas.Count} ARENAS", new Vector2(r.center.x, r.yMin + 70f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                return;
            }

            foreach (CoverSpec cv in layout.Cover)
            {
                Vector2 min = o + new Vector2(cv.MinX, cv.MinY) * s, max = o + new Vector2(cv.MaxX, cv.MaxY) * s;
                _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.Cover, 0.15f));
                _canvas.Rect(min, max, 1.4f, NeonPalette.Cover, 0.8f);
            }
            DrawSpawn(o + new Vector2(layout.Spawn0X, layout.Spawn0Y) * s, layout.Spawn0Heading, NeonPalette.Teams[0]);
            DrawSpawn(o + new Vector2(layout.Spawn1X, layout.Spawn1Y) * s, layout.Spawn1Heading, NeonPalette.Teams[1]);

            DrawWrapped(layout.Blurb, new Vector2(r.center.x, r.yMin + 92f), r.width - 60f, 9f, NeonPalette.Text);
            if (layout.Draft)
                _canvas.Text("DRAFT  ·  AWAITING YOUR SIGN-OFF", new Vector2(r.center.x, r.yMin + 172f), 8f, NeonPalette.Amber, TextAlign.Center, 0.4f);
        }

        private void DrawSpawn(Vector2 p, float heading, Color team)
        {
            _canvas.Circle(p, 7f, 1.6f, team, 1f, 16);
            _canvas.Line(p, p + NeonCanvas.Dir(heading) * 14f, 1.6f, team, 1f);
        }

        private void DrawQuestionMark(Vector2 c, Color color)
        {
            float pulse = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 3f);
            _canvas.Circle(c, 70f, 1.4f, NeonPalette.WithAlpha(color, 0.3f + 0.2f * pulse), 0.6f, 48);
            _canvas.Text("?", c + new Vector2(0f, -45f), 90f, NeonPalette.WithAlpha(color, pulse), TextAlign.Center, 1.4f, 0.09f);
        }

        /// <summary>Centered word-wrapped text, top line at <paramref name="topBaseline"/>.</summary>
        private void DrawWrapped(string text, Vector2 topBaseline, float maxWidth, float height, Color color)
        {
            string[] words = text.ToUpperInvariant().Split(' ');
            string line = "";
            float y = topBaseline.y;
            var lines = new List<string>();
            foreach (string word in words)
            {
                string attempt = line.Length == 0 ? word : line + " " + word;
                if (StrokeFont.Measure(attempt, height) > maxWidth && line.Length > 0) { lines.Add(line); line = word; }
                else line = attempt;
            }
            if (line.Length > 0) lines.Add(line);
            // Grow downward from just under the name row; at most three lines fit above the panel's bottom edge.
            if (lines.Count > 3) { lines.RemoveRange(3, lines.Count - 3); lines[2] = lines[2].TrimEnd('.') + "..."; }
            foreach (string l in lines)
            {
                _canvas.Text(l, new Vector2(topBaseline.x, y), height, color, TextAlign.Center, 0.25f);
                y -= height * 1.7f;
            }
        }
    }
}
