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
        // Selections: 0 = RANDOM, otherwise catalog index + 1. Slots 2 and 3 are the lime and white robots.
        private readonly int[] _botSel = { 0, 0, 0, 0 };
        private int _arenaSel;
        // What this match actually uses after random picks are resolved.
        private readonly int[] _botPicked = { 0, 1, 2, 3 };
        private int _arenaPicked;
        // Focus: 0 cyan robot, 1 arena, 2 magenta robot, 3 radar toggle, 4 start button, 5 format, 6 moving radar,
        // 7 still radar, 8 mode, 9 drones, 10 lime robot, 11 white robot, 12 your ability, 13 seed, 14 bot library. Tab and Up/Down walk FocusOrder.
        private int _focus = 4;
        private static int[] FocusOrder => new[] { 0, 12, 10, 1, 2, 11, 8, 3, 5, 9, 6, 4, 7, FocusLibrary, FocusSeed };

        // Match mode (designer 2026-12-16): one-on-one, 3- or 4-robot free-for-all, or 2v2 teams.
        private const int ModeDuel = 0, ModeFfa3 = 1, ModeFfa4 = 2, ModeTeams = 3;
        private int _mode = ModeDuel;
        private int RobotCount => _mode == ModeDuel ? 2 : _mode == ModeFfa3 ? 3 : 4;
        private static string ModeName(int mode) =>
            mode == ModeDuel ? "1V1" : mode == ModeFfa3 ? "3-ROBOT FREE-FOR-ALL" : mode == ModeFfa4 ? "4-ROBOT FREE-FOR-ALL" : "2V2 TEAMS";
        /// <summary>Hostile drones for the next match (slider, 0-6).</summary>
        private int _droneCount;
        private const int MaxDrones = 6;
        private Rect _droneTrack;

        private bool FocusVisible(int f) =>
            f == 10 ? RobotCount >= 3 : f == 11 ? RobotCount >= 4 : f == 5 ? RobotCount == 2 : true;

        private void MoveFocus(int step)
        {
            int[] order = FocusOrder;
            int i = Array.IndexOf(order, _focus);
            if (i < 0) i = 0;
            for (int n = 0; n < order.Length; n++)
            {
                i = Wrap(i + step, order.Length);
                if (FocusVisible(order[i])) { _focus = order[i]; return; }
            }
        }
        /// <summary>Radar range multipliers for the next match (sliders on this screen), starting from the game's defaults.</summary>
        private float _radarMoving = new ArenaConfig().RadarMovingRangeMultiplier, _radarStill = new ArenaConfig().RadarStillRangeMultiplier;
        private const float MovingMin = 0.1f, MovingMax = 2f, StillMin = 0.5f, StillMax = 3f, SliderStep = 0.05f;
        private Rect _movingTrack, _stillTrack;
        private int _dragSlider = -1;
        /// <summary>Radar sees through cover, or is blocked by it (the default).</summary>
        private bool _radarThroughCover = false;
        private Match _previewMatch;
        private readonly List<(Rect rect, Action action)> _hits = new List<(Rect, Action)>();

        private void EnterSetup()
        {
            LoadSetup();
            _inSetup = true;
            _libraryOpen = false;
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
            // Rolled after the arena, so one-on-one picks stay what they were for every seed.
            for (int i = 2; i < 4; i++)
            {
                int roll = rng.Next(Library.Bots.Count);
                _botPicked[i] = _botSel[i] == 0 ? roll : _botSel[i] - 1;
            }
        }

        private void Change(int column, int delta)
        {
            if (column == 3) _radarThroughCover = !_radarThroughCover;
            else if (column == FocusSeed) { seed = Mathf.Clamp(seed + delta, 0, MaxSeed); _seedFresh = true; }
            else if (column == 12) _abilitySel[HumanRobot] = CycleAbility(_abilitySel[HumanRobot], delta);
            else if (column == 8)
            {
                _mode = Wrap(_mode + delta, 4);
                if (RobotCount != 2) _seriesBestOf = 1;
            }
            else if (column == 9) _droneCount = Mathf.Clamp(_droneCount + delta, 0, MaxDrones);
            else if (column == 10 || column == 11)
            {
                int side = column == 10 ? 2 : 3;
                _botSel[side] = Wrap(_botSel[side] + delta, Library.Bots.Count + 1);
            }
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
                if (!FocusVisible(_focus)) _focus = 4;
                if (k.tabKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame) MoveFocus(1);
                if (k.upArrowKey.wasPressedThisFrame) MoveFocus(-1);
                if (k.leftArrowKey.wasPressedThisFrame) Change(_focus, -1);
                if (k.rightArrowKey.wasPressedThisFrame) Change(_focus, 1);
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                {
                    if (_focus == FocusLibrary) OpenLibrary(); else StartFromSetup();
                    return;
                }
                if (k.lKey.wasPressedThisFrame) { OpenLibrary(); return; }
                if (k.escapeKey.wasPressedThisFrame && _match != null) { SaveSetup(); _inSetup = false; return; }
                if (k.escapeKey.wasPressedThisFrame || (k.backspaceKey.wasPressedThisFrame && _focus != FocusSeed)) { EnterTitle(); return; }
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
                    else if (Grow(_droneTrack).Contains(at)) _dragSlider = 9;
                }
                if (!m.leftButton.isPressed) _dragSlider = -1;
                if (_dragSlider >= 0)
                {
                    _focus = _dragSlider;
                    Rect t = _dragSlider == 6 ? _movingTrack : _dragSlider == 7 ? _stillTrack : _droneTrack;
                    float f = Mathf.Clamp01((at.x - t.xMin) / t.width);
                    if (_dragSlider == 9) { _droneCount = Mathf.RoundToInt(f * MaxDrones); return; }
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

            BackButton(_hits, _match != null ? "BACK TO THE MATCH  ·  ESC" : "TITLE MENU  ·  ESC", _match != null ? (Action)(() => { SaveSetup(); _inSetup = false; }) : EnterTitle);
            if (_match != null) PutButton(_hits, new Rect(86f, h - 60f, 56f, 42f), Icon.Leave, null, "TITLE MENU  ·  BACKSPACE", NeonPalette.Text, true, EnterTitle);
            PutButton(_hits, new Rect(w - 76f, h - 60f, 56f, 42f), Icon.Library, null, "THE BOTS THE AI WROTE FOR YOU  ·  L", NeonPalette.Energy, true, OpenLibrary, _focus == FocusLibrary);

            // Robot columns: one robot per side in 1v1; with 3-4 robots each side splits into two half-height panels.
            int n = RobotCount;
            const float low = 262f, tall = 550f, halfTall = 271f;
            if (n == 2) DrawRobotColumn(0, new Rect(60f, low, 420f, tall));
            else { DrawRobotColumn(0, new Rect(60f, low + tall - halfTall, 420f, halfTall)); DrawRobotColumn(2, new Rect(60f, low, 420f, halfTall)); }
            DrawArenaColumn(new Rect(530f, low, 540f, tall));
            if (n == 4) { DrawRobotColumn(1, new Rect(1120f, low + tall - halfTall, 420f, halfTall)); DrawRobotColumn(3, new Rect(1120f, low, 420f, halfTall)); }
            else DrawRobotColumn(1, new Rect(1120f, low, 420f, tall));

            // Option row: mode, radar rule, format, drones. All pictures; the tips have the words.
            Rect Tile(int i) => new Rect(60f + i * 375f, 200f, 355f, 46f);
            Rect mode = Tile(0);
            OptionTile(mode, 8, n == 2 ? NeonPalette.Text : NeonPalette.Spark, ModeName(_mode), true);
            DrawModeIcons(mode.center, n, _mode == ModeTeams, 12f);

            Rect toggle = Tile(1);
            Color tc = _radarThroughCover ? NeonPalette.Amber : NeonPalette.Teams[0];
            OptionTile(toggle, 3, tc, _radarThroughCover ? "RADAR SEES THROUGH COVER" : "COVER BLOCKS RADAR", false);
            DrawIcon(_radarThroughCover ? Icon.SeeThrough : Icon.SeeBlocked, toggle.center, 15f, tc, _focus == 3 ? 0.9f : 0.5f);

            DrawFormatToggle(Tile(2), n == 2);
            _droneTrack = DrawDroneSlider(Tile(3));

            // Radar range sliders either side of the start button.
            _movingTrack = DrawSlider(6, new Rect(60f, 128f, 460f, 48f), Icon.RadarMoving, "RADAR RANGE WHILE DRIVING", _radarMoving, MovingMin, MovingMax, new ArenaConfig().RadarMovingRangeMultiplier);
            _stillTrack = DrawSlider(7, new Rect(w - 520f, 128f, 460f, 48f), Icon.RadarStill, "RADAR RANGE STANDING STILL", _radarStill, StillMin, StillMax, new ArenaConfig().RadarStillRangeMultiplier);

            PutButton(_hits, new Rect(w * 0.5f - 160f, 120f, 320f, 64f), Icon.Play, "START", _seriesBestOf > 1 ? $"A SERIES, BEST OF {_seriesBestOf}  ·  ENTER" : "ENTER", NeonPalette.Bright, true, StartFromSetup, _focus == 4, 18f);
            DrawSeedRow(w * 0.5f);
        }

        /// <summary>The frame of one option: a click (or the right arrow) steps it, the arrows at its ends step either way.</summary>
        private void OptionTile(Rect r, int column, Color c, string tip, bool arrows)
        {
            bool f = _focus == column;
            _canvas.Rect(r.min, r.max, f ? 1.8f : 1f, NeonPalette.WithAlpha(c, f ? 0.9f : 0.35f), f ? 0.8f : 0.2f);
            _hits.Add((r, () => { _focus = column; Change(column, 1); }));
            Tip(r, tip, f);
            if (!arrows) return;
            StepArrow(new Rect(r.xMin, r.yMin, 44f, r.height), column, -1, c);
            StepArrow(new Rect(r.xMax - 44f, r.yMin, 44f, r.height), column, 1, c);
        }

        private void StepArrow(Rect r, int column, int step, Color c)
        {
            DrawIcon(step < 0 ? Icon.Left : Icon.Right, r.center, 8f, NeonPalette.WithAlpha(c, _focus == column ? 1f : 0.5f), 0.4f);
            _hits.Insert(0, (r, () => { _focus = column; Change(column, step); }));
        }

        /// <summary>The drone count: six drones, lit up to the number picked; click or drag along them. Returns the track rect.</summary>
        private Rect DrawDroneSlider(Rect r)
        {
            bool focused = _focus == 9;
            Color c = _droneCount > 0 ? NeonPalette.Drone : NeonPalette.Text;
            _canvas.Rect(r.min, r.max, focused ? 1.8f : 1f, NeonPalette.WithAlpha(c, focused ? 0.9f : 0.35f), focused ? 0.8f : 0.2f);
            Rect track = new Rect(r.xMin + 34f, r.center.y - 2f, r.width - 68f, 4f);
            for (int i = 0; i <= MaxDrones; i++)
            {
                var at = new Vector2(Mathf.Lerp(track.xMin, track.xMax, i / (float)MaxDrones), r.center.y);
                bool lit = i == 0 ? _droneCount == 0 : i <= _droneCount;
                DrawIcon(i == 0 ? Icon.Nothing : Icon.Drone, at, 10f, NeonPalette.WithAlpha(lit ? c : NeonPalette.TextDim, lit ? 1f : 0.45f), lit ? 0.6f : 0f);
            }
            Tip(r, _droneCount == 0 ? "NO HOSTILE DRONES" : _droneCount == 1 ? "1 HOSTILE DRONE" : $"{_droneCount} HOSTILE DRONES", focused);
            return track;
        }

        private static string RobotColorName(int side) => side == 0 ? "CYAN" : side == 1 ? "MAGENTA" : side == 2 ? "LIME" : "WHITE";

        private static Rect Grow(Rect r) => new Rect(r.xMin - 10f, r.yMin - 14f, r.width + 20f, r.height + 28f);

        /// <summary>A radar range slider: its icon, a track with a knob and a tick at the default, and the value. Returns the track rect.</summary>
        private Rect DrawSlider(int column, Rect r, Icon icon, string tip, float value, float min, float max, float def)
        {
            bool focused = _focus == column;
            Color c = NeonPalette.Teams[0];
            float cy = r.center.y;
            DrawIcon(icon, new Vector2(r.xMin + 18f, cy), 13f, focused ? NeonPalette.Bright : c, focused ? 0.9f : 0.4f);
            Rect track = new Rect(r.xMin + 74f, cy - 3f, r.width - 170f, 6f);
            _canvas.FillRect(track.min, track.max, NeonPalette.WithAlpha(c, 0.15f));
            _canvas.Rect(track.min, track.max, focused ? 1.6f : 1f, NeonPalette.WithAlpha(c, focused ? 0.9f : 0.45f), focused ? 0.7f : 0.2f);
            float fd = Mathf.InverseLerp(min, max, def), fv = Mathf.InverseLerp(min, max, value);
            float dx = Mathf.Lerp(track.xMin, track.xMax, fd);
            _canvas.Line(new Vector2(dx, track.yMin - 6f), new Vector2(dx, track.yMax + 6f), 1f, NeonPalette.TextDim, 0.2f);
            Vector2 knob = new Vector2(Mathf.Lerp(track.xMin, track.xMax, fv), track.center.y);
            _canvas.FillCircle(knob, 8f, NeonPalette.WithAlpha(NeonPalette.Background, 1f));
            _canvas.Circle(knob, 8f, focused ? 2f : 1.4f, focused ? NeonPalette.Bright : c, focused ? 1.2f : 0.6f, 20);
            StepArrow(new Rect(track.xMin - 32f, cy - 18f, 20f, 36f), column, -1, c);
            StepArrow(new Rect(track.xMax + 12f, cy - 18f, 20f, 36f), column, 1, c);
            _canvas.Text($"{value * 100f:0}%", new Vector2(r.xMax, cy - StrokeFont.Size(12f) * 0.5f), 12f, focused ? NeonPalette.Bright : c, TextAlign.Right, focused ? 0.8f : 0.3f);
            Tip(r, tip, focused);
            return track;
        }

        /// <summary>A panel you pick something in: the name at <paramref name="rowOffset"/> with arrows either side ("" when random: the big ? says it).</summary>
        private void DrawColumnFrame(int column, Rect r, Color accent, string choice, string tip, float rowOffset)
        {
            bool focused = _focus == column;
            _hits.Add((r, () => _focus = column));
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, focused ? 0.45f : 0.3f));
            _canvas.Rect(r.min, r.max, focused ? 2.2f : 1.2f, NeonPalette.WithAlpha(accent, focused ? 0.95f : 0.4f), focused ? 1f : 0.3f);
            Tip(r, tip, focused);
            float rowY = r.yMin + rowOffset;
            _canvas.Text(Fit(choice, 18f, r.width - 130f), new Vector2(r.center.x, rowY), 18f, accent, TextAlign.Center, focused ? 1f : 0.6f);
            StepArrow(new Rect(r.xMin + 10f, rowY - 14f, 50f, 46f), column, -1, accent);
            StepArrow(new Rect(r.xMax - 60f, rowY - 14f, 50f, 46f), column, 1, accent);
        }

        private void DrawRobotColumn(int side, Rect r)
        {
            Color team = NeonPalette.Teams[side];
            int sel = _botSel[side];
            bool random = sel == 0, half = r.height < 400f;
            int column = side == 0 ? 0 : side == 1 ? 2 : side == 2 ? 10 : 11;
            string who = side == HumanRobot ? "YOUR ROBOT" : "A COMPUTER COACH'S ROBOT";
            string tip = random ? who + ": A RANDOM ONE" : $"{who}: {Library.Bots[sel - 1].Name.ToUpperInvariant()}\n{Library.Bots[sel - 1].Blurb}";
            DrawColumnFrame(column, r, team, random ? "" : Library.Bots[sel - 1].Name.ToUpperInvariant(), tip, half ? 64f : 96f);
            // Whose it is, in the corner; in 2v2 in its team's colour.
            DrawIcon(side == HumanRobot ? Icon.Person : Icon.Robot, new Vector2(r.xMin + 30f, r.yMax - 30f), 12f, _mode == ModeTeams ? NeonPalette.Teams[side % 2] : team, 0.6f);
            if (side == HumanRobot) DrawAbilityPick(r, half);

            Vector2 c = new Vector2(r.center.x, r.yMin + (half ? 175f : 325f));
            if (random) { DrawQuestionMark(c, team, half ? 0.7f : 1f); return; }
            // The previews face the middle of the screen, like they're squaring off.
            Robot preview = PreviewRobot(side, Library.Bots[sel - 1]);
            DrawRobot(preview, c, preview.Heading + Mathf.Sin(Time.unscaledTime * 0.8f + side) * 6f, half ? 1.7f : 3.2f, team, true);
        }

        /// <summary>
        /// The abilities along the bottom of your robot's panel, the picked one lit (designer 2026-12-16: picked per human
        /// robot before the match; computer robots get theirs from the CPU coach).
        /// </summary>
        private void DrawAbilityPick(Rect panel, bool half)
        {
            const int column = 12;
            float tile = 62f, gap = 8f, high = half ? 36f : 46f;
            float x = panel.center.x - (tile * AbilityChoices.Length + gap * (AbilityChoices.Length - 1)) * 0.5f, y = panel.yMin + (half ? 12f : 22f);
            foreach (AbilityType a in AbilityChoices)
            {
                AbilityType pick = a;
                bool on = _abilitySel[HumanRobot] == a;
                var r = new Rect(x, y, tile, high);
                Color c = a == AbilityType.None ? NeonPalette.Text : AbilityColor(a);
                PutButton(_hits, r, AbilityIcon(a), null, null, on ? c : NeonPalette.WithAlpha(NeonPalette.TextDim, 1f), true, () => { _focus = column; _abilitySel[HumanRobot] = pick; }, on, 13f, true);
                if (on && _focus == column) _canvas.Rect(r.min - Vector2.one * 4f, r.max + Vector2.one * 4f, 1.4f, NeonPalette.WithAlpha(NeonPalette.Bright, 0.9f), 0.6f);
                Tip(r, a == AbilityType.None ? "NO ABILITY THIS MATCH" : $"{AbilityLongName(a)}  ·  ONCE A MATCH\n{AbilityBlurb(a)}", on && _focus == column);
                x += tile + gap;
            }
        }

        private void DrawArenaColumn(Rect r)
        {
            bool random = _arenaSel == 0;
            ArenaLayout layout = random ? null : _arenas[_arenaSel - 1];
            DrawColumnFrame(1, r, NeonPalette.Cover, random ? "" : layout.Name.ToUpperInvariant(), random ? $"A RANDOM ONE OF THE {_arenas.Count} ARENAS" : $"{layout.Name}\n{layout.Blurb}", 96f);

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

            if (layout.Draft)
                _canvas.Text("DRAFT", new Vector2(r.center.x, r.yMin + 172f), 8f, NeonPalette.Amber, TextAlign.Center, 0.4f);
        }

        private void DrawSpawn(Vector2 p, float heading, Color team)
        {
            _canvas.Circle(p, 7f, 1.6f, team, 1f, 16);
            _canvas.Line(p, p + NeonCanvas.Dir(heading) * 14f, 1.6f, team, 1f);
        }

        private void DrawQuestionMark(Vector2 c, Color color, float scale = 1f)
        {
            float pulse = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 3f);
            _canvas.Circle(c, 70f * scale, 1.4f, NeonPalette.WithAlpha(color, 0.3f + 0.2f * pulse), 0.6f, 48);
            _canvas.Text("?", c + new Vector2(0f, -45f * scale), 90f * scale, NeonPalette.WithAlpha(color, pulse), TextAlign.Center, 1.4f, 0.09f);
        }
    }
}
