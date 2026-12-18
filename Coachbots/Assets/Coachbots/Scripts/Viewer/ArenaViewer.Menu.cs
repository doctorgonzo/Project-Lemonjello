using System;
using System.Collections.Generic;
using Coachbots.Tutorial;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The Esc menu over a match, the tutorial or an online room: resume, restart, OPTIONS, and the ways out. A local match
    /// and the tutorial stop while it's open; an online match plays on behind it. Nothing is left on a single Esc any more.
    /// Also here: the outline on whatever the pointer is over, and the "press it twice" keys.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private bool _menuOpen;
        private int _menuFocus;
        private readonly List<(Icon icon, string label, string tip, Color color, Action act)> _menuItems = new List<(Icon, string, string, Color, Action)>();

        private void OpenMenu()
        {
            if (_voiceHeld || _voiceFinishing) StopVoice(false);
            if (_orderOpen) CloseOrderLine();
            _menuOpen = true;
            _menuFocus = 0;
            _menuItems.Clear();
            _menuItems.Add((Icon.Play, "RESUME", "ESC", NeonPalette.Bright, CloseMenu));
            if (_tutOn)
            {
                if (!TutorialFullScreen) _menuItems.Add((Icon.Retry, "RESTART", "START THIS LESSON AGAIN", NeonPalette.Teams[0], () => { CloseMenu(); StartLesson(_tutIndex); }));
                _menuItems.Add((Icon.Options, "OPTIONS", null, NeonPalette.Energy, OpenOptions));
                _menuItems.Add((Icon.Leave, "LEAVE", LeaveNote(), NeonPalette.Amber, LeaveTutorial));
            }
            else if (_screen == NetScreen.Room)
            {
                _menuItems.Add((Icon.Options, "OPTIONS", null, NeonPalette.Energy, OpenOptions));
                _menuItems.Add((Icon.Leave, "LEAVE", LeaveNote(), NeonPalette.Amber, LeaveRoom));
            }
            else
            {
                _menuItems.Add((Icon.Retry, "RESTART", InSeries ? "THE SAME ROUND AGAIN" : "THE SAME MATCH AGAIN", NeonPalette.Teams[0], () => { CloseMenu(); NewMatch(seed); }));
                _menuItems.Add((Icon.Robot, "SETUP", "OTHER ROBOTS, ANOTHER ARENA", NeonPalette.Teams[1], () => { CloseMenu(); EnterSetup(); }));
                _menuItems.Add((Icon.Options, "OPTIONS", null, NeonPalette.Energy, OpenOptions));
                _menuItems.Add((Icon.Leave, "LEAVE", "BACK TO THE TITLE MENU", NeonPalette.Amber, EnterTitle));
            }
        }

        private void CloseMenu()
        {
            _menuOpen = false;
            // After a finished match: what comes next waits its full few seconds again.
            if (_overSince >= 0f && _screen == NetScreen.None && !_tutOn) _overSince = Time.unscaledTime;
        }

        /// <summary>What leaving costs: the LEAVE button's tip.</summary>
        private string LeaveNote()
        {
            if (_tutOn) return _tutIndex > 0 ? $"HOW TO PLAY REMEMBERS YOU GOT TO LESSON {_tutIndex + 1}" : "BACK TO THE TITLE MENU";
            if (Online && !_roomScreenOverMatch && !_match.IsOver) return CanOrderOnline ? "YOUR ROBOT FIGHTS ON WITHOUT YOU" : "STOP WATCHING";
            return InBreak && MySeat() >= 0 ? "LEAVING LOSES YOUR NOTE" : "BACK TO THE ROOM LIST";
        }

        private void UpdateMenu()
        {
            if (_optionsOpen) { UpdateOptions(); return; }
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { CloseMenu(); return; }
                if (k.downArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame) _menuFocus = (_menuFocus + 1) % _menuItems.Count;
                if (k.upArrowKey.wasPressedThisFrame) _menuFocus = (_menuFocus + _menuItems.Count - 1) % _menuItems.Count;
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) { _menuItems[_menuFocus].act(); return; }
            }
            FocusUnderPointer(ref _menuFocus, _menuItems.Count);
            ClickNetHits();
        }

        private void DrawMenu()
        {
            _netHits.Clear();
            const float step = 66f;
            int n = _menuItems.Count;
            var c = new Vector2(_cfg.ArenaWidth * 0.5f, _cfg.ArenaHeight * 0.5f);
            float top = c.y + n * step * 0.5f + 24f;
            var min = new Vector2(c.x - 200f, top - n * step - 36f);
            var max = new Vector2(c.x + 200f, top);
            _canvas.Hush(min, max, 0f);
            _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.9f));
            _canvas.Rect(min, max, 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 1f);
            for (int i = 0; i < n; i++)
            {
                (Icon icon, string label, string tip, Color color, Action act) = _menuItems[i];
                NetButton(new Rect(c.x - 160f, top - 24f - 54f - i * step, 320f, 54f), label, color, true, act, _menuFocus == i, 13f, icon, tip);
            }
        }

        /// <summary>The clickable way into the menu, at the right end of the strip over the arena.</summary>
        private void DrawMenuButton()
        {
            var r = new Rect(_cfg.ArenaWidth - 130f, _cfg.ArenaHeight + Margin + 29f, 130f, 17f);
            _canvas.Rect(r.min, r.max, 1f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 0.2f);
            _canvas.Text("MENU  ·  ESC", new Vector2(r.center.x, r.yMin + 4f), 9f, NeonPalette.Text, TextAlign.Center, 0.2f);
            _barHits.Add((r, OpenMenu));
        }

        // ------------------------------------------------------------ the pointer

        private Vector2 _pointer, _pointerScreen;
        private bool _pointerOn, _pointerMoved;

        private void TrackPointer()
        {
            Mouse m = Mouse.current;
            _pointerOn = _pointerMoved = false;
            Keyboard k = Keyboard.current;
            if (k != null && (k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame || k.leftArrowKey.wasPressedThisFrame
                || k.rightArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame)) _keysLast = true;
            if (m == null) return;
            Vector2 at = m.position.ReadValue();
            _pointerOn = _cam.pixelRect.Contains(at);
            _pointerMoved = _pointerOn && (at - _pointerScreen).sqrMagnitude > 0.5f;
            if (_pointerMoved) _keysLast = false;
            _pointerScreen = at;
            _pointer = _cam.ScreenToWorldPoint(at);
        }

        /// <summary>On a menu whose first buttons are its keyboard choices in order: pointing at one chooses it.</summary>
        private void FocusUnderPointer(ref int focus, int entries)
        {
            if (!_pointerMoved) return;
            for (int i = 0; i < Mathf.Min(entries, _netHits.Count); i++)
                if (_netHits[i].rect.Contains(_pointer)) { focus = i; return; }
        }

        /// <summary>Lights up whatever a click would press. Drawn last, over every screen.</summary>
        private void DrawHover()
        {
            if (!_pointerOn || _sliderDragging >= 0 || _dragSlider >= 0) return;
            foreach ((Rect r, Action _) in ActiveHits())
            {
                if (!r.Contains(_pointer)) continue;
                bool panel = r.width * r.height > 60000f; // a whole column: just its edge
                if (!panel) _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.Bright, 0.10f));
                _canvas.Rect(r.min, r.max, panel ? 1.4f : 2f, NeonPalette.WithAlpha(NeonPalette.Bright, panel ? 0.35f : 0.9f), panel ? 0.2f : 0.7f);
                return;
            }
        }

        // ------------------------------------------------------------ keys pressed twice

        private const float ConfirmSeconds = 2f;
        private char _armedKey;
        private float _armedUntil;
        /// <summary>T couldn't open the order line: what's typed after it isn't meant for the match's keys.</summary>
        private float _keysQuietUntil;
        private bool KeysQuiet => Time.unscaledTime < _keysQuietUntil;

        /// <summary>Throwing a running match away takes the same key twice within two seconds.</summary>
        private bool PressedTwice(char key, string what)
        {
            if (_match == null || _match.IsOver) return true;
            float now = Time.unscaledTime;
            if (_armedKey == key && now < _armedUntil) { _armedKey = '\0'; return true; }
            _armedKey = key;
            _armedUntil = now + ConfirmSeconds;
            Flash($"PRESS {key} AGAIN TO {what}", ConfirmSeconds);
            return false;
        }
    }
}
