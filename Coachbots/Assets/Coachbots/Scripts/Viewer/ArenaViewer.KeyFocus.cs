using System;
using System.Collections.Generic;
using Coachbots.Audio;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Keyboard use of the screens made of plain buttons (sign-in, the room list, a room): the arrows move an outline from
    /// button to button by where they are on screen, Tab goes through them in order, and Enter presses the outlined one.
    /// The buttons are rebuilt every frame, so the outline is kept as a place, not as a button.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private bool _keyFocus;
        private Vector2 _keyAt;

        private bool KeyFocusUsed => _keyFocus && !_menuOpen && !_optionsOpen && !_serverEditOpen && !_diffOpen;

        private int KeyFocusIndex()
        {
            int best = -1;
            float near = 60f; // a button that moved further than this isn't the same one
            for (int i = 0; i < _netHits.Count; i++)
            {
                float d = Vector2.Distance(_netHits[i].rect.center, _keyAt);
                if (d < near) { near = d; best = i; }
            }
            return best;
        }

        /// <summary>Arrows, Tab and Enter. True if Enter pressed the outlined button (the screen may have changed).</summary>
        private bool UpdateKeyFocus(Keyboard k, bool tab = true)
        {
            if (_pointerMoved) _keyFocus = false;
            if (k == null || _netHits.Count == 0) return false;
            int dx = (k.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (k.leftArrowKey.wasPressedThisFrame ? 1 : 0);
            int dy = (k.upArrowKey.wasPressedThisFrame ? 1 : 0) - (k.downArrowKey.wasPressedThisFrame ? 1 : 0);
            bool next = tab && k.tabKey.wasPressedThisFrame;
            int at = _keyFocus ? KeyFocusIndex() : -1;
            if (dx != 0 || dy != 0 || next)
            {
                int to = at;
                if (at < 0) to = 0;
                else if (next) to = (at + 1) % _netHits.Count;
                else
                {
                    Vector2 from = _netHits[at].rect.center, dir = dx != 0 ? new Vector2(dx, 0f) : new Vector2(0f, dy);
                    float best = float.MaxValue;
                    for (int i = 0; i < _netHits.Count; i++)
                    {
                        Vector2 d = _netHits[i].rect.center - from;
                        float along = Vector2.Dot(d, dir), off = Mathf.Abs(d.x * dir.y - d.y * dir.x);
                        // Sideways moves stay in the row; up and down may drift to the nearest button.
                        if (i == at || along < 4f || (dx != 0 && off > 40f)) continue;
                        float cost = along + off * (dx != 0 ? 3f : 0.35f);
                        if (cost < best) { best = cost; to = i; }
                    }
                }
                _keyFocus = true;
                _keyAt = _netHits[to].rect.center;
                Sfx(SfxId.Focus);
                return false;
            }
            if (at < 0 || !(k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) return false;
            Sfx(SfxId.Confirm);
            _netHits[at].action();
            return true;
        }

        private void DrawKeyFocus()
        {
            if (!KeyFocusUsed || (_screen != NetScreen.Lobby && _screen != NetScreen.Room && _screen != NetScreen.SignIn)) return;
            if (_screen == NetScreen.Room && Online && !_roomScreenOverMatch) return;
            int i = KeyFocusIndex();
            if (i < 0) return;
            Rect r = _netHits[i].rect;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.Bright, 0.10f));
            _canvas.Rect(r.min, r.max, 2.4f, NeonPalette.Bright, 0.9f);
        }

        // ------------------------------------------------------------ the room list's pages

        private const int LobbyRows = 10;
        private int _lobbyFirst;

        private void ScrollLobby(int rows) =>
            _lobbyFirst = Mathf.Clamp(_lobbyFirst + rows, 0, Mathf.Max(0, _lobbyRooms.Count - LobbyRows));

        private void UpdateLobbyScroll(Keyboard k)
        {
            if (k != null && k.pageDownKey.wasPressedThisFrame) ScrollLobby(LobbyRows);
            if (k != null && k.pageUpKey.wasPressedThisFrame) ScrollLobby(-LobbyRows);
            Mouse m = Mouse.current;
            float wheel = m != null ? m.scroll.ReadValue().y : 0f;
            ScrollLobby(wheel == 0f ? 0 : -Math.Sign(wheel)); // 0 keeps the page in range as rooms close
        }

        private void DrawLobbyPager(float cx)
        {
            if (_lobbyRooms.Count <= LobbyRows) return;
            DrawPager(cx, 212f, _lobbyFirst, Mathf.Min(_lobbyFirst + LobbyRows, _lobbyRooms.Count), _lobbyRooms.Count, d => ScrollLobby(d * LobbyRows));
        }
    }
}
