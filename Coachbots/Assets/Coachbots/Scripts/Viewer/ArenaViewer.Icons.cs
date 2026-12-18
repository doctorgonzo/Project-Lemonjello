using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The menus say as little as possible (designer 2026-12-18): line icons instead of labels, and the words (with the key,
    /// if there is one) in a tip that shows when the pointer or the keyboard is on the thing. The match screen keeps its
    /// readouts. Which icon stands for what is my call, flagged.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private enum Icon
        {
            None, Back, Options, Question, Power, Robot, Globe, Cannon, Glove, Dice, Library, Drone, SeeThrough, SeeBlocked,
            RadarMoving, RadarStill, Trophy, Versus, Pencil, Trash, Check, Cross, Send, Code, Plus, Person, Crown, Eye, Retry,
            Save, Music, Speaker, Talk, Mic, Headphones, Ear, Monitor, Size, Warning, Arena, Server, Leave, Play,
            Overdrive, Repair, Smoke, Nothing, Menu, Left, Right, Download, Google, Discord,
        }

        private static Icon AbilityIcon(Coachbots.Api.AbilityType a) =>
            a == Coachbots.Api.AbilityType.Overdrive ? Icon.Overdrive : a == Coachbots.Api.AbilityType.EmergencyRepair ? Icon.Repair
            : a == Coachbots.Api.AbilityType.Smoke ? Icon.Smoke : Icon.Nothing;

        /// <summary>Draws an icon centred on <paramref name="c"/>, <paramref name="size"/> from its middle to its edge.</summary>
        private void DrawIcon(Icon icon, Vector2 c, float size, Color color, float glow = 0.5f)
        {
            if (icon == Icon.None) return;
            // Coordinates below run from -10 to 10; lines stay about as thick whatever the size.
            float k = size / 10f, lw = Mathf.Clamp(size * 0.14f, 1.4f, 4f) / k;
            void L(float x0, float y0, float x1, float y1) => _canvas.Line(new Vector2(x0, y0), new Vector2(x1, y1), lw, color, glow);
            void P(bool closed, params float[] xy)
            {
                var pts = new Vector2[xy.Length / 2];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
                _canvas.Polyline(pts, closed, lw, color, glow);
            }
            void A(float x, float y, float r, float from, float to) => _canvas.Arc(new Vector2(x, y), r, from, to, lw, color, glow, 28);
            void D(float x, float y, float r) => _canvas.FillCircle(new Vector2(x, y), r, color, 12);
            void R(float x0, float y0, float x1, float y1) => P(true, x0, y0, x1, y0, x1, y1, x0, y1);

            _canvas.PushTransform(c, 0f, k);
            switch (icon)
            {
                case Icon.Back: L(-8, 0, 8, 0); P(false, -2, 6, -8, 0, -2, -6); break;
                case Icon.Left: P(false, 4, 8, -5, 0, 4, -8); break;
                case Icon.Right: P(false, -4, 8, 5, 0, -4, -8); break;
                case Icon.Menu: L(-8, 6, 8, 6); L(-8, 0, 8, 0); L(-8, -6, 8, -6); break;
                case Icon.Options: L(-9, 6, 9, 6); L(-9, 0, 9, 0); L(-9, -6, 9, -6); D(4, 6, 2.6f); D(-4, 0, 2.6f); D(2, -6, 2.6f); break;
                case Icon.Question: A(0, 4, 4.5f, -60, 180); L(2.2f, 0.1f, 0, -3); L(0, -3, 0, -4.5f); D(0, -8, 1.3f); break;
                case Icon.Power: A(0, -1, 8, 125, 415); L(0, 1, 0, 9); break;
                case Icon.Robot: R(-8, -8, 8, 4); D(-3.5f, -2, 1.6f); D(3.5f, -2, 1.6f); L(0, 4, 0, 8); D(0, 8.6f, 1.4f); break;
                case Icon.Globe:
                {
                    A(0, 0, 9, 0, 360); L(-9, 0, 9, 0);
                    A(-7.5f, 0, 11.7f, -50, 50); A(7.5f, 0, 11.7f, 130, 230);
                    break;
                }
                case Icon.Cannon: A(-5, -5, 4, 0, 360); L(-5, 0, 1, 6); L(-1, -4, 5, 2); L(1, 6, 5, 2); D(8, 8, 1.8f); break;
                case Icon.Glove: P(true, -4, -9, 4, -9, 4, -4, 8, 0, 8, 5, 5, 8, -2, 8, -5, 5, -8, 2, -7, -1, -4, -1); L(-4, -5, 4, -5); break;
                case Icon.Dice: R(-8, -8, 8, 8); D(-4, 4, 1.5f); D(4, 4, 1.5f); D(0, 0, 1.5f); D(-4, -4, 1.5f); D(4, -4, 1.5f); break;
                case Icon.Library: R(-9, 4, 9, 9); R(-9, -2.5f, 9, 2.5f); R(-9, -9, 9, -4); D(-6, 6.5f, 1f); D(-6, 0, 1f); D(-6, -6.5f, 1f); break;
                case Icon.Drone: L(-6, -6, 6, 6); L(-6, 6, 6, -6); A(-6, 6, 3, 0, 360); A(6, 6, 3, 0, 360); A(-6, -6, 3, 0, 360); A(6, -6, 3, 0, 360); break;
                case Icon.SeeThrough:
                case Icon.SeeBlocked:
                    D(-9, 0, 1.6f); A(-9, 0, 5, -40, 40); R(-1, -9, 3, 9);
                    if (icon == Icon.SeeThrough) { A(-9, 0, 15.5f, -28, 28); A(-9, 0, 19, -24, 24); }
                    break;
                case Icon.RadarMoving: D(-8, -1, 1.6f); A(-8, -1, 6, -45, 45); A(-8, -1, 11, -45, 45); L(0, -9, 8, -9); P(false, 5, -6, 8, -9, 5, -12); break;
                case Icon.RadarStill: D(-8, -1, 1.6f); A(-8, -1, 6, -45, 45); A(-8, -1, 11, -45, 45); A(-8, -1, 16, -45, 45); break;
                case Icon.Trophy: P(true, -5, 9, 5, 9, 4, 1, 0, -2, -4, 1); L(0, -2, 0, -7); L(-4, -8, 4, -8); A(-6, 5.5f, 2.8f, 90, 270); A(6, 5.5f, 2.8f, -90, 90); break;
                case Icon.Versus: L(-6, -6, 6, 6); L(-6, 6, 6, -6); break;
                case Icon.Pencil: P(true, -8, -8, -6.5f, -3, 5, 8.5f, 8.5f, 5, -3, -6.5f); L(2, 5.5f, 5.5f, 2); break;
                case Icon.Trash: P(true, -5, 4, -4, -9, 4, -9, 5, 4); L(-8, 5, 8, 5); L(-2.5f, 8, 2.5f, 8); L(-1.6f, -6, -1.6f, 1); L(1.6f, -6, 1.6f, 1); break;
                case Icon.Check: P(false, -8, 0, -2.5f, -6, 8, 6); break;
                case Icon.Cross: L(-6, -6, 6, 6); L(-6, 6, 6, -6); break;
                case Icon.Send: P(true, -8, -8, 9, 0, -8, 8, -4, 0); L(-4, 0, 9, 0); break;
                case Icon.Code: P(false, -4, 6, -9.5f, 0, -4, -6); P(false, 4, 6, 9.5f, 0, 4, -6); L(-1.5f, -7, 1.5f, 7); break;
                case Icon.Plus: L(-8, 0, 8, 0); L(0, -8, 0, 8); break;
                case Icon.Person: A(0, 4, 4, 0, 360); A(0, -9, 7.5f, 0, 180); L(-7.5f, -9, 7.5f, -9); break;
                case Icon.Crown: P(true, -8, -6, -8, 5, -3.5f, 0, 0, 7, 3.5f, 0, 8, 5, 8, -6); break;
                case Icon.Eye: A(0, -6, 10.8f, 34, 146); A(0, 6, 10.8f, 214, 326); D(0, 0, 2.8f); break;
                case Icon.Retry: A(0, 0, 7.5f, 70, 360); P(false, -1.5f, 10.5f, 2.6f, 7, -1.5f, 3.5f); break;
                case Icon.Save: R(-8, -8, 8, 8); R(-4, 2, 4, 8); R(-5, -8, 5, -2); break;
                case Icon.Music: D(-5, -6, 2.8f); D(5, -4, 2.8f); L(-2.6f, -6, -2.6f, 7); L(7.4f, -4, 7.4f, 9); L(-2.6f, 7, 7.4f, 9); break;
                case Icon.Speaker: P(true, -8, 3, -4, 3, 1, 8, 1, -8, -4, -3, -8, -3); A(1, 0, 4.5f, -45, 45); A(1, 0, 8.5f, -45, 45); break;
                case Icon.Talk: P(true, -9, 8, 9, 8, 9, -3, 0, -3, -5, -9, -4, -3, -9, -3); D(-4, 2.5f, 1.2f); D(0, 2.5f, 1.2f); D(4, 2.5f, 1.2f); break;
                case Icon.Mic: A(0, 6, 3.2f, 0, 180); A(0, 0, 3.2f, 180, 360); L(-3.2f, 0, -3.2f, 6); L(3.2f, 0, 3.2f, 6); A(0, 0, 6.5f, 180, 360); L(0, -6.5f, 0, -10); break;
                case Icon.Headphones: A(0, 0, 8, 0, 180); R(-10, -8, -6, 0); R(6, -8, 10, 0); break;
                case Icon.Ear: A(0, 3, 6, -40, 180); A(0, 3, 2.6f, 0, 180); L(4.6f, -0.9f, 1.5f, -5); A(-1.5f, -6, 3.2f, 180, 378); break;
                case Icon.Monitor: R(-9, -4, 9, 8); L(0, -4, 0, -8); L(-4, -8, 4, -8); break;
                case Icon.Size: L(-7, -7, 7, 7); P(false, 1, 7, 7, 7, 7, 1); P(false, -1, -7, -7, -7, -7, -1); break;
                case Icon.Warning: P(true, -9, -7, 9, -7, 0, 9); L(0, 3.5f, 0, -1.5f); D(0, -4.2f, 1.2f); break;
                case Icon.Arena: R(-10, -6, 10, 6); R(-5, -2, -1, 3); R(3, -4, 6, 0); break;
                case Icon.Server: R(-8, 1.5f, 8, 8); R(-8, -8, 8, -1.5f); D(-5, 4.8f, 1.2f); D(-5, -4.8f, 1.2f); break;
                case Icon.Leave: P(false, 1, 8, -8, 8, -8, -8, 1, -8); L(-3, 0, 9, 0); P(false, 5, 4, 9, 0, 5, -4); break;
                case Icon.Play: P(true, -5, 8, 8, 0, -5, -8); break;
                case Icon.Overdrive: P(false, -8, 7, -1, 0, -8, -7); P(false, 0, 7, 7, 0, 0, -7); break;
                case Icon.Repair: A(0, 0, 9, 0, 360); L(-5, 0, 5, 0); L(0, -5, 0, 5); break;
                case Icon.Smoke: A(-5, -2, 4, 90, 290); A(0, 2, 5.5f, 20, 170); A(5.5f, -2, 4, -110, 100); L(-4, -5.8f, 4, -5.8f); break;
                case Icon.Nothing: A(0, 0, 7.5f, 0, 360); L(-5.3f, -5.3f, 5.3f, 5.3f); break;
                // The sign-in buttons' own marks, as line drawings (designer 2026-12-18); Google's keeps its four colours.
                case Icon.Google:
                {
                    Color own = color;
                    bool off = own == NeonPalette.Dead;
                    lw *= 1.8f;
                    color = off ? own : new Color(1f, 0.33f, 0.28f); A(0, 0, 8, 42, 150);
                    color = off ? own : new Color(1f, 0.78f, 0.12f); A(0, 0, 8, 150, 212);
                    color = off ? own : new Color(0.25f, 0.85f, 0.42f); A(0, 0, 8, 212, 312);
                    color = off ? own : new Color(0.32f, 0.60f, 1f); A(0, 0, 8, 312, 360); L(0.5f, 0, 8, 0);
                    break;
                }
                case Icon.Discord:
                    P(true, -9.5f, -5, -7.5f, 4, -4, 6.8f, -2.6f, 5, 2.6f, 5, 4, 6.8f, 7.5f, 4, 9.5f, -5, 5, -8, 3.4f, -5.4f, -3.4f, -5.4f, -5, -8);
                    D(-3.4f, -0.4f, 1.9f); D(3.4f, -0.4f, 1.9f);
                    break;
                case Icon.Download: L(0, 9, 0, -3); P(false, -5, 2, 0, -3, 5, 2); P(false, -8, -4, -8, -8, 8, -8, 8, -4); break;
            }
            _canvas.PopTransform();
        }

        // ------------------------------------------------------------ buttons

        /// <summary>
        /// A button with an icon, a word or both. The tip is registered even while it's greyed out, so it can say why.
        /// <paramref name="first"/>: checked before what's already clickable (a button inside a clickable panel).
        /// </summary>
        private void PutButton(List<(Rect rect, Action action)> hits, Rect r, Icon icon, string label, string tip, Color c, bool enabled, Action action,
            bool focused = false, float textSize = 13f, bool first = false)
        {
            if (!enabled) c = NeonPalette.Dead;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, focused ? 0.14f : 0.05f));
            _canvas.Rect(r.min, r.max, focused ? 2.4f : 1.5f, NeonPalette.WithAlpha(c, focused ? 1f : 0.75f), focused ? 1.1f : 0.5f);
            float glow = focused ? 0.9f : 0.5f;
            bool words = !string.IsNullOrEmpty(label);
            if (icon != Icon.None)
            {
                float size = Mathf.Min(r.height * 0.28f, 16f);
                if (!words) DrawIcon(icon, r.center, size, c, glow);
                else
                {
                    float total = size * 2f + 14f + StrokeFont.Measure(label, textSize), x = r.center.x - total * 0.5f;
                    DrawIcon(icon, new Vector2(x + size, r.center.y), size, c, glow);
                    _canvas.Text(label, new Vector2(x + size * 2f + 14f, r.center.y - StrokeFont.Size(textSize) * 0.5f), textSize, c, TextAlign.Left, glow);
                }
            }
            else if (words) _canvas.Text(label, new Vector2(r.center.x, r.center.y - StrokeFont.Size(textSize) * 0.5f), textSize, c, TextAlign.Center, glow);
            if (tip != null) Tip(r, tip, focused);
            if (!enabled) return;
            if (first) hits.Insert(0, (r, action)); else hits.Add((r, action));
        }

        /// <summary>The way back, in the same corner of every menu.</summary>
        private void BackButton(List<(Rect rect, Action action)> hits, string tip, Action action, Icon icon = Icon.Back) =>
            PutButton(hits, new Rect(20f, _cfg.ArenaHeight - 60f, 56f, 42f), icon, null, tip, NeonPalette.Text, true, action);

        /// <summary>An icon with a few words beside it, as one block; returns where it landed (for a tip).</summary>
        private Rect IconText(Icon icon, string text, Vector2 at, float textSize, Color color, TextAlign align = TextAlign.Center, float glow = 0.4f)
        {
            float cap = StrokeFont.Size(textSize), size = cap * 0.85f, gap = string.IsNullOrEmpty(text) ? 0f : cap * 0.8f;
            float wide = size * 2f + gap + StrokeFont.Measure(text ?? "", textSize);
            float x = align == TextAlign.Left ? at.x : align == TextAlign.Center ? at.x - wide * 0.5f : at.x - wide;
            DrawIcon(icon, new Vector2(x + size, at.y), size, color, glow);
            _canvas.Text(text, new Vector2(x + size * 2f + gap, at.y - cap * 0.5f), textSize, color, TextAlign.Left, glow);
            return new Rect(x - 6f, at.y - cap - 5f, wide + 12f, cap * 2f + 10f);
        }

        /// <summary>What a screen is, at its top: an icon where a title was.</summary>
        private void ScreenIcon(Icon icon) => DrawIcon(icon, new Vector2(_cfg.ArenaWidth * 0.5f, 840f), 21f, NeonPalette.Bright, 0.35f);

        /// <summary>The match mode as a picture: one robot against one, a crowd of them, or two pairs.</summary>
        private void DrawModeIcons(Vector2 c, int robots, bool teams, float size, float alpha = 1f)
        {
            bool sides = teams || robots == 2;
            int n = robots + (sides ? 1 : 0);
            float step = size * 2.5f, x = c.x - (n - 1) * step * 0.5f;
            for (int i = 0, robot = 0; i < n; i++, x += step)
            {
                if (sides && i == robots / 2) { DrawIcon(Icon.Versus, new Vector2(x, c.y), size * 0.7f, NeonPalette.WithAlpha(NeonPalette.Text, 0.8f * alpha), 0.2f); continue; }
                int color = teams ? robot / 2 : robot;
                DrawIcon(Icon.Robot, new Vector2(x, c.y), size, NeonPalette.WithAlpha(NeonPalette.Teams[color], alpha), 0.5f);
                robot++;
            }
        }

        // ------------------------------------------------------------ tips

        private readonly List<(Rect rect, string text, bool focused)> _tips = new List<(Rect, string, bool)>();
        /// <summary>The keyboard was used last, so tips follow the keyboard's choice and not the resting pointer.</summary>
        private bool _keysLast;
        private Rect _tipRect;
        private float _tipSince;

        private void Tip(Rect r, string text, bool focused = false) => _tips.Add((r, text, focused));

        /// <summary>The words for whatever is pointed at (or chosen with the keyboard). Drawn last, over everything.</summary>
        private void DrawTip()
        {
            if (_sliderDragging >= 0 || _dragSlider >= 0) return;
            int pick = -1;
            Vector2 at = _pointer;
            bool point = _pointerOn && !_keysLast;
            if (_keysLast && KeyFocusUsed)
            {
                int hit = KeyFocusIndex();
                if (hit >= 0) { at = _netHits[hit].rect.center; point = true; }
            }
            float smallest = float.MaxValue;
            for (int i = 0; i < _tips.Count; i++)
            {
                (Rect r, string _, bool focused) = _tips[i];
                if (point ? !r.Contains(at) : !(_keysLast && focused)) continue;
                if (r.width * r.height < smallest) { smallest = r.width * r.height; pick = i; } // a button inside a panel wins
            }
            if (pick < 0) { _tipRect = default; return; }
            (Rect on, string text, bool _) = _tips[pick];
            if (on != _tipRect) { _tipRect = on; _tipSince = Time.unscaledTime; }
            if (Time.unscaledTime - _tipSince < 0.2f || string.IsNullOrEmpty(text)) return;

            const float size = 10f;
            float lineH = StrokeFont.Size(size) * 1.6f, wide = 0f;
            var lines = new List<string>();
            foreach (string part in text.Split('\n')) lines.AddRange(WrapText(part, size, 460f));
            foreach (string l in lines) wide = Mathf.Max(wide, StrokeFont.Measure(l, size));
            float w = wide + 24f, h = lines.Count * lineH + 12f;
            float viewTop = _cam.transform.position.y + _cam.orthographicSize - 4f;
            float x = Mathf.Clamp(on.center.x - w * 0.5f, 6f, _cfg.ArenaWidth - w - 6f);
            float y = on.yMax + 8f;
            if (on.height > 250f) y = on.yMax - h - 8f; // a whole panel: inside it, not over its neighbours
            if (y + h > viewTop) y = on.yMin - 8f - h;
            if (y < 4f) y = Mathf.Clamp(on.yMax - h - 8f, 4f, viewTop - h); // a panel as tall as the screen: inside it
            var min = new Vector2(x, y);
            var max = new Vector2(x + w, y + h);
            _canvas.Rect(min, max, 1.4f, NeonPalette.WithAlpha(NeonPalette.Bright, 0.8f), 0.3f);
            _canvas.Backdrop(min + Vector2.one, max - Vector2.one, NeonPalette.WithAlpha(NeonPalette.Background, 1f));
            for (int i = 0; i < lines.Count; i++)
                _canvas.Text(lines[i], new Vector2(x + 12f, max.y - 8f - lineH * (i + 0.75f)), size, i == 0 ? NeonPalette.Bright : NeonPalette.Text, TextAlign.Left, 0.2f);
        }
    }
}
