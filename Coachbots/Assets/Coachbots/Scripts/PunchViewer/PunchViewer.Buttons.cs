using System;
using System.Collections.Generic;
using Coachbots.Audio;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// The mouse (designer, 2026-12-17: nothing in Punch! should need the keyboard). Screens draw buttons as they go
    /// (immediate mode): each registers where it is and what it does, and the next frame's click runs the topmost one
    /// under the pointer. The keys still work as shortcuts. Talking has a button too: hold it like the V key.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private readonly List<(Rect rect, Action action)> _hits = new List<(Rect, Action)>();
        private Vector2 _pointer;
        private bool _pointerOk;
        /// <summary>The mouse moved this frame. Menus follow the pointer only then, so one lying still doesn't fight the arrow keys.</summary>
        private bool _pointerMoved;
        private Rect _talkRect;
        /// <summary>The talk button was pressed this frame / is the one holding the line open.</summary>
        private bool _talkPress, _talkByMouse;

        /// <summary>Before anything else each frame: where the pointer is, and a click on last frame's buttons.</summary>
        private void HandlePointer()
        {
            Mouse m = Mouse.current;
            _pointerOk = m != null && _cam != null;
            _pointerMoved = false;
            if (!_pointerOk) return;
            Vector2 was = _pointer;
            _pointer = _cam.ScreenToWorldPoint(m.position.ReadValue());
            _pointerMoved = (_pointer - was).sqrMagnitude > 0.5f || m.leftButton.wasPressedThisFrame;
            if (!m.leftButton.wasPressedThisFrame) return;
            if (_talkRect.width > 0f && _talkRect.Contains(_pointer)) { _talkPress = true; return; }
            // The topmost: drawn last, registered last.
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (!_hits[i].rect.Contains(_pointer)) continue;
                Sfx(SfxId.Confirm, 0.6f);
                _hits[i].action();
                return;
            }
        }

        /// <summary>Called as drawing starts: last frame's buttons are gone.</summary>
        private void ClearHits()
        {
            _hits.Clear();
            _talkRect = default;
        }

        private bool Hover(Rect r) => _pointerOk && r.Contains(_pointer);

        /// <summary>A whole area that does something when clicked (a menu panel); drawn by its owner.</summary>
        private void HitArea(Rect r, Action action) => _hits.Add((r, action));

        /// <summary>A neon button. Disabled ones show dim and do nothing.</summary>
        private void Button(Rect r, string label, Color c, Action action, bool enabled = true, float size = 13f, bool lit = false)
        {
            bool hover = enabled && Hover(r);
            if (!enabled) c = NeonPalette.TextDim;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill.linear, 0.95f));
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, lit ? 0.32f : hover ? 0.22f : 0.08f));
            _canvas.Rect(r.min, r.max, hover || lit ? 2.5f : 1.5f, NeonPalette.WithAlpha(c, enabled ? 0.95f : 0.45f), hover || lit ? 0.8f : 0.4f);
            _canvas.Text(label, new Vector2(r.center.x, r.center.y - size * 0.45f), size, enabled ? (hover ? NeonPalette.Bright : c) : NeonPalette.TextDim, TextAlign.Center, hover ? 0.5f : 0.25f);
            if (enabled) _hits.Add((r, action));
        }

        private static Rect Box(float cx, float cy, float w, float h) => new Rect(cx - w * 0.5f, cy - h * 0.5f, w, h);

        /// <summary>A row of buttons centred on <paramref name="cx"/>.</summary>
        private void ButtonRow(float cx, float cy, float h, float gap, params (string label, Color colour, Action action, float width)[] buttons)
        {
            float total = -gap;
            foreach (var b in buttons) total += b.width + gap;
            float x = cx - total * 0.5f;
            foreach (var b in buttons)
            {
                Button(new Rect(x, cy - h * 0.5f, b.width, h), b.label, b.colour, b.action);
                x += b.width + gap;
            }
        }

        // ------------------------------------------------------------ in the fight

        /// <summary>The hold-to-talk button, bottom left: press and hold, speak, let go (the same as holding V).</summary>
        private void DrawTalkButton()
        {
            if (!CanTalk || (Online && _watching) || _spectating) return;
            Rect r = new Rect(-HalfW + 40f, -530f, 260f, 74f);
            if (_voiceUnavailable && !LocalEar.Use) { Button(r, _voiceOffInWindows ? "TURN ON VOICE" : "TRY VOICE AGAIN", NeonPalette.Red, FixVoice, true, 15f); return; }
            _talkRect = r;
            bool live = _voiceHeld;
            bool hover = Hover(r);
            Color c = live ? NeonPalette.Red : NeonPalette.Teams[_me];
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill.linear, 0.95f));
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, live ? 0.35f : hover ? 0.2f : 0.08f));
            _canvas.Rect(r.min, r.max, live || hover ? 3f : 2f, c, live ? 1f : 0.6f);
            float pulse = live ? 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 10f) : 1f;
            _canvas.FillCircle(new Vector2(r.xMin + 36f, r.center.y), 11f, NeonPalette.WithAlpha(c, pulse), 14);
            _canvas.Text(live ? "LISTENING..." : InBreak ? "HOLD TO TALK" : "HOLD TO SHOUT", new Vector2(r.xMin + 62f, r.center.y + 2f), 16f, live ? NeonPalette.Bright : c, TextAlign.Left, 0.5f);
            _canvas.Text("OR HOLD V", new Vector2(r.xMin + 62f, r.center.y - 20f), 9f, NeonPalette.TextDim, TextAlign.Left, 0f);
        }

        /// <summary>Bottom right: pause, speed, camera, and the way out.</summary>
        private void DrawToolbar()
        {
            float h = 32f, gap = 8f, y = -514f, x = HalfW - 40f;
            var row = new List<(string, Color, Action, float)>();
            if (!Online)
            {
                row.Add((_paused ? "RESUME" : "PAUSE", NeonPalette.Bright, () => _paused = !_paused, 100f));
                row.Add(($"SPEED x{_speed:0}", NeonPalette.Bright, CycleSpeed, 110f));
            }
            row.Add(("CAMERA", NeonPalette.Bright, CycleCamera, 100f));
            if (_spectating) row.Add(("NEXT FIGHT", NeonPalette.Bright, NextOnCard, 120f));
            else if (!Online && !_career) row.Add(("REMATCH", NeonPalette.Bright, Rematch, 110f));
            row.Add((Online ? "ROOM" : "MENU", NeonPalette.Amber, LeaveFight, 90f));
            float total = -gap;
            foreach (var b in row) total += b.Item4 + gap;
            float left = x - total;
            foreach (var (label, colour, action, width) in row)
            {
                Button(new Rect(left, y - h * 0.5f, width, h), label, colour, action, true, 11f);
                left += width + gap;
            }
        }

        /// <summary>On the stool or before the first bell: ring it now (online: READY, it rings once both corners are).</summary>
        private void DrawBellButton()
        {
            if (!InBreak) return;
            string label = Online ? (_watching ? null : "READY") : PreFight ? "RING THE BELL" : "NEXT ROUND";
            if (label == null) return;
            Button(Box(0f, 334f, 220f, 36f), label, NeonPalette.Amber, SkipBreak, true, 13f);
        }

        private void CycleSpeed() { _speed = _speed >= 4f ? 1f : _speed * 2f; Note($"SPEED x{_speed:0}"); }
        private void CycleCamera() { _scene.Mode = (CameraMode)(((int)_scene.Mode + 1) % 3); Note("CAMERA: " + _scene.Mode.ToString().ToUpperInvariant()); }
        private void Rematch() { NewFight(); Note("REMATCH"); }

        /// <summary>Esc or MENU / ROOM: single-player goes to the menu, online back to the room (the fight goes on there).</summary>
        private void LeaveFight()
        {
            if (Online) { if (_inCorner) EndCorner(); _sayQueue.Clear(); _screen = Screen.Lobby; }
            else ToMenu();
        }

        /// <summary>The result screen's buttons: what next, the coaching report, and the way out.</summary>
        private void DrawResultButtons(float y)
        {
            var row = new List<(string, Color, Action, float)>();
            if (!Online)
            {
                if (_career)
                {
                    bool won = _match.Result.Winner == 0;
                    bool champion = won && CareerBeaten >= Punch.PunchOpponents.Ladder().Count;
                    if (champion) row.Add((NewCareerLabel, NeonPalette.Amber, NewCareer, 200f));
                    else row.Add((won ? "NEXT FIGHT" : "TRY AGAIN", NeonPalette.Amber, StartCareerFight, 170f));
                }
                else if (_spectating) row.Add((_cardIndex + 1 < _card.Count ? $"NEXT FIGHT ({_cardIndex + 2} OF {_card.Count})" : "A NEW CARD", NeonPalette.Amber, NextOnCard, 260f));
                else row.Add(("REMATCH", NeonPalette.Amber, Rematch, 150f));
            }
            row.Add((_showReport ? "THE RESULT" : _spectating ? "FIGHT REPORT" : "COACHING REPORT", NeonPalette.Bright, () => _showReport = !_showReport, 200f));
            row.Add((Online ? "BACK TO THE ROOM" : "MENU", NeonPalette.Bright, LeaveFight, Online ? 200f : 120f));
            ButtonRow(0f, y, 36f, 12f, row.ToArray());
        }
    }
}
