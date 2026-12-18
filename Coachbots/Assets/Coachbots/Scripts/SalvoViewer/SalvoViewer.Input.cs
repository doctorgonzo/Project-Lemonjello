using System;
using Coachbots.Audio;
using Coachbots.Net;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// Keys and clicks. Everything that can be clicked is registered as it's drawn (<see cref="Hot"/>); outside of giving
    /// orders, the arrow keys walk those same buttons, Enter presses the chosen one (or the screen's main one), and the
    /// mouse lights up what it's over. The order box is a small line editor: caret, key repeat, paste.
    /// </summary>
    public sealed partial class SalvoViewer
    {
        private Vector2 _mouseAt, _focusAt;
        private bool _focusOn;
        private bool _blocked;            // drawing a screen with a panel over it: it's only for looking at
        private Action _main;             // what Enter does with nothing chosen
        private Rect _hover, _hoverNow;

        private void ReadMouse()
        {
            Mouse m = Mouse.current;
            _mouseAt = m == null ? new Vector2(-9999f, -9999f) : (Vector2)_cam.ScreenToWorldPoint(m.position.ReadValue());
        }

        /// <summary>Makes a rectangle clickable (and reachable with the arrows). True while the mouse or the arrows are on it.</summary>
        private bool Hot(Rect r, Action action, bool main = false)
        {
            if (_blocked) return false;
            _hits.Add((r, action));
            if (main) _main = action;
            if (_focusOn) return r.Contains(_focusAt);
            if (!r.Contains(_mouseAt)) return false;
            _hoverNow = r;
            return true;
        }

        private void HoverSound()
        {
            if (_hoverNow != _hover && _hoverNow.width > 0f) _music?.PlaySfx(SfxId.Focus, 0.5f);
            _hover = _hoverNow;
            _hoverNow = default;
        }

        private void Click()
        {
            Mouse m = Mouse.current;
            if (m == null) return;
            if (m.delta.ReadValue().sqrMagnitude > 4f) _focusOn = false;
            if (!m.leftButton.wasPressedThisFrame) return;
            foreach ((Rect rect, Action action) in _hits.ToArray())
            {
                if (!rect.Contains(_mouseAt)) continue;
                Play(Sfx.Click, 0.5f);
                action();
                return;
            }
        }

        /// <summary>The arrows and Enter belong to the buttons, not the order box.</summary>
        private bool MenuKeys => _overlay != Overlay.None || _screen != Screen.Play || _game == null
            || _game.State.Phase == SalvoRoomPhase.Shop || _game.State.Phase == SalvoRoomPhase.Over || _game.CanSkip;

        private void HandleKeys()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { Escape(); return; }
            if (k.f10Key.wasPressedThisFrame) ToggleMute();
            if (k.f9Key.wasPressedThisFrame) ToggleFollow();
            if (MenuKeys) { Navigate(k); return; }
            EditOrder(k);
            Key[] fkeys = { Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8 };
            for (int i = 0; i < fkeys.Length && i < PickerItems.Length; i++)
                if (k[fkeys[i]].wasPressedThisFrame) _game.PickItem(PickerItems[i]);
        }

        /// <summary>One step back: the panel on top, then words half said or typed, and a running match only after asking.</summary>
        private void Escape()
        {
            _music?.PlaySfx(SfxId.Back, 0.6f);
            if (_overlay != Overlay.None) { CloseOverlay(); return; }
            if (_screen == Screen.Play && _game != null)
            {
                if (Talking) { CancelVoice(); _game.Hold(false); Hint("NEVER MIND"); return; }
                if (_input.Length > 0) { ClearInput(); return; }
                if (_game.State.Phase != SalvoRoomPhase.Over && (_game.Me >= 0 || !_game.Online)) { Open(Overlay.Pause); return; }
            }
            Back();
        }

        private void Navigate(Keyboard k)
        {
            Vector2 dir = k.upArrowKey.wasPressedThisFrame ? Vector2.up : k.downArrowKey.wasPressedThisFrame ? Vector2.down
                : k.leftArrowKey.wasPressedThisFrame ? Vector2.left : k.rightArrowKey.wasPressedThisFrame ? Vector2.right : Vector2.zero;
            if (dir != Vector2.zero && _hits.Count > 0)
            {
                if (!_focusOn) { _focusOn = true; _focusAt = First(); }
                else if (Nearest(dir, out Vector2 to)) _focusAt = to;
                _music?.PlaySfx(SfxId.Focus, 0.6f);
            }
            if (!k.enterKey.wasPressedThisFrame && !k.numpadEnterKey.wasPressedThisFrame) return;
            Action go = _main;
            if (_focusOn) foreach ((Rect rect, Action action) in _hits) if (rect.Contains(_focusAt)) { go = action; break; }
            if (go == null) return;
            Play(Sfx.Click, 0.5f);
            go();
        }

        /// <summary>The main button, or the topmost one.</summary>
        private Vector2 First()
        {
            Rect best = _hits[0].rect;
            foreach ((Rect rect, Action action) in _hits)
            {
                if (_main != null && action == _main) return rect.center;
                if (rect.center.y > best.center.y + 1f) best = rect;
            }
            return best.center;
        }

        private bool Nearest(Vector2 dir, out Vector2 to)
        {
            to = _focusAt;
            float best = float.MaxValue;
            foreach ((Rect rect, Action _) in _hits)
            {
                if (rect.Contains(_focusAt)) continue;
                Vector2 d = rect.center - _focusAt;
                float along = Vector2.Dot(d, dir), across = Mathf.Abs(d.x * dir.y - d.y * dir.x);
                if (along < 5f || across > along * 6f) continue;
                float score = along + across * 2f;
                if (score < best) { best = score; to = rect.center; }
            }
            return best < float.MaxValue;
        }

        // ------------------------------------------------------------ the order box

        private int _caret;
        private KeyControl _repeatKey;
        private float _repeatAt;

        /// <summary>True on the press, then again and again while the key stays down.</summary>
        private bool Repeats(KeyControl key)
        {
            if (key.wasPressedThisFrame) { _repeatKey = key; _repeatAt = Now + 0.4f; return true; }
            if (_repeatKey != key || !key.isPressed || Now < _repeatAt) return false;
            _repeatAt = Now + 0.035f;
            return true;
        }

        private void ClearInput() { _input.Clear(); _caret = 0; }

        private void Insert(string text)
        {
            int room = MaxWords - _input.Length;
            if (room <= 0 || string.IsNullOrEmpty(text)) return;
            if (text.Length > room) text = text.Substring(0, room);
            _caret = Mathf.Clamp(_caret, 0, _input.Length);
            _input.Insert(_caret, text);
            _caret += text.Length;
        }

        private void OnTextInput(char ch)
        {
            if (_screen != Screen.Play || _overlay != Overlay.None || _game == null || !_game.CanSpeak || Talking || char.IsControl(ch)) return;
            Insert(ch.ToString());
            _music?.PlaySfx(SfxId.Type);
        }

        private void EditOrder(Keyboard k)
        {
            _caret = Mathf.Clamp(_caret, 0, _input.Length);
            bool ctrl = k.ctrlKey.isPressed;
            if (_caret > 0 && Repeats(k.backspaceKey))
            {
                int from = _caret - 1;
                if (ctrl) { while (from > 0 && _input[from] == ' ') from--; while (from > 0 && _input[from - 1] != ' ') from--; }
                _input.Remove(from, _caret - from);
                _caret = from;
            }
            if (_caret < _input.Length && Repeats(k.deleteKey)) _input.Remove(_caret, 1);
            if (Repeats(k.leftArrowKey)) _caret = Mathf.Max(0, _caret - 1);
            if (Repeats(k.rightArrowKey)) _caret = Mathf.Min(_input.Length, _caret + 1);
            if (k.homeKey.wasPressedThisFrame) _caret = 0;
            if (k.endKey.wasPressedThisFrame) _caret = _input.Length;
            if (ctrl && k.vKey.wasPressedThisFrame && _game.CanSpeak)
            {
                var clean = new System.Text.StringBuilder();
                foreach (char c in GUIUtility.systemCopyBuffer ?? "") clean.Append(char.IsControl(c) ? ' ' : c);
                Insert(clean.ToString().Trim());
            }
            if ((k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && _game.CanSpeak && _input.ToString().Trim().Length > 0)
            {
                _game.Say(_input.ToString(), Now);
                ClearInput();
            }
        }
    }
}
