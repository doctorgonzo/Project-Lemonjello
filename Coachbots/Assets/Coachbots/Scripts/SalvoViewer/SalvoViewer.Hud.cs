using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>Playing: the shot clock and wind on top; radio, order box, weapon picker and feed below; the shop and results over the field.</summary>
    public sealed partial class SalvoViewer
    {
        /// <summary>The weapon picker, in order (F1 to F8).</summary>
        private static readonly SalvoItem[] PickerItems =
        {
            SalvoItem.Basic, SalvoItem.Heavy, SalvoItem.Nuke, SalvoItem.Cluster, SalvoItem.DirtBall, SalvoItem.DirtWall, SalvoItem.RepairKit, SalvoItem.Digout,
        };

        private static readonly SalvoItem[] ShopItems =
        {
            SalvoItem.Heavy, SalvoItem.Nuke, SalvoItem.Cluster, SalvoItem.DirtBall, SalvoItem.DirtWall,
            SalvoItem.LightShield, SalvoItem.HeavyShield, SalvoItem.RepairKit, SalvoItem.Parachute, SalvoItem.Digout,
        };

        private static string ItemBlurb(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Heavy: return "TWICE THE BLAST";
                case SalvoItem.Nuke: return "A HUGE BLAST";
                case SalvoItem.Cluster: return "SPLITS IN FIVE AT THE TOP";
                case SalvoItem.DirtBall: return "PILES DIRT WHERE IT LANDS";
                case SalvoItem.DirtWall: return "A WALL IN FRONT OF YOU";
                case SalvoItem.LightShield: return "SOAKS DAMAGE THIS ROUND";
                case SalvoItem.HeavyShield: return "SOAKS MORE DAMAGE";
                case SalvoItem.RepairKit: return "HEALS INSTEAD OF A SHOT";
                case SalvoItem.Parachute: return "NO FALL DAMAGE, ONCE";
                case SalvoItem.Digout: return "CLEARS DIRT OFF YOU";
                default: return "";
            }
        }

        private float ClockLeft => _game is SalvoOnlineGame on ? on.SecondsLeft(Now) : _game.State.SecondsLeft;

        private void DrawPlay()
        {
            SalvoMirror m = _game.Mirror;
            SalvoStateInfo s = _game.State;
            Rect view = View;
            if (m != null)
            {
                UpdateFollow(m.Match);
                PushCamera();
                DrawLand(_world, m.Match, m.Round.Seed);
                for (int i = 0; i < m.Match.Cannons.Count; i++) DrawCannon(_world, m.Match.Cannons[i], i, BarrelAngle(m.Match, i), i == _game.Me);
                DrawShells(_world, m.Match);
                DrawFx(_world);
                DrawCannonLabels(_world, m.Match);
                DrawAimPreview(_world, m.Match);
                _world.PopTransform();
            }
            else DrawBackdrop();
            _world.FillRect(new Vector2(view.xMin, view.yMin), new Vector2(view.xMax, 0f), SalvoColors.Ground);

            DrawTopBand(s);
            DrawBottomPanel(s, m);
            bool landed = m != null && m.Match.RoundOver && m.Current == null && m.Queued == 0;
            if (!landed) _roundOverAt = -1f; else if (_roundOverAt < 0f) _roundOverAt = Now;
            if (s.Phase == SalvoRoomPhase.Shop) DrawShop(s);
            else if (s.Phase == SalvoRoomPhase.Over) DrawOver(s);
            else if (landed && Now - _roundOverAt > 0.5f) DrawRoundOver(m.Match);
            else if (m == null) _ui.Text("WAITING FOR THE ROUND...", new Vector2(MapW * 0.5f, 520f), 26f, SalvoColors.Ink, TextAlign.Center, 0f);
            if (_game.GunnerNote.Length > 0) _ui.Text(_game.GunnerNote, new Vector2(MapW * 0.5f, MapH - 110f), 18f, SalvoColors.Warn, TextAlign.Center, 0f);
            if (_game is SalvoOnlineGame on && on.OutOfStep)
                _ui.Text("OUT OF STEP WITH THE SERVER: WHAT YOU SEE MAY NOT BE WHAT HAPPENED", new Vector2(MapW * 0.5f, MapH - 76f), 20f, SalvoColors.Bad, TextAlign.Center, 0f);
        }

        private static string Named(string name, bool me)
        {
            name = name.ToUpperInvariant();
            return me && name != "YOU" ? name + " (YOU)" : name;
        }

        private float _roundOverAt = -1f;

        /// <summary>The round's result, for the moment before the shop (or the final results).</summary>
        private void DrawRoundOver(SalvoMatch m)
        {
            SalvoResult r = m.Result;
            int me = _game.Me;
            bool won = !r.Draw && me >= 0 && me < m.Cannons.Count && m.Cannons[me].Team == r.WinnerTeam;
            string who = "";
            foreach (SalvoCannon c in m.Cannons) if (c.Team == r.WinnerTeam) who += (who.Length > 0 ? " & " : "") + c.Name.ToUpperInvariant();
            string head = r.Draw ? "ROUND DRAWN" : won ? "YOU WIN THE ROUND" : who + (who.Contains(" & ") ? " WIN THE ROUND" : " WINS THE ROUND");
            string why = r.Reason == "turn limit" ? $"{m.Config.TurnLimit} VOLLEYS ARE UP: " + (r.Draw ? "HEALTH IS LEVEL" : "MOST HEALTH LEFT WINS") : r.Draw ? "NOBODY IS LEFT STANDING" : "LAST ONE STANDING";
            float pop = Mathf.Clamp01((Now - _roundOverAt - 0.5f) / 0.18f), size = Mathf.Lerp(84f, 60f, pop);
            Vector2 at = new Vector2(MapW * 0.5f, 600f);
            _ui.FillRect(new Vector2(0f, at.y - 70f), new Vector2(MapW, at.y + 90f), NeonPalette.WithAlpha(SalvoColors.Panel, 0.8f * pop));
            Fitted(head, at, size, MapW - 80f, NeonPalette.WithAlpha(won ? SalvoColors.Good : SalvoColors.Accent, pop));
            _ui.Text(why, at + new Vector2(0f, -46f), 22f, NeonPalette.WithAlpha(SalvoColors.Ink, pop), TextAlign.Center, 0f);
        }

        // ------------------------------------------------------------ top band

        private void DrawTopBand(SalvoStateInfo s)
        {
            float cx = MapW * 0.5f, y = MapH + 20f;
            string big, small = "";
            Color col = SalvoColors.Ink;
            switch (s.Phase)
            {
                case SalvoRoomPhase.Clock:
                    float left = ClockLeft;
                    big = Mathf.CeilToInt(left).ToString();
                    col = left <= 3f ? SalvoColors.Bad : SalvoColors.Ink;
                    small = s.AllIn ? "ORDERS IN: FIRING" : _game.CanSpeak ? "CALL YOUR SHOT" : "SHOT CLOCK";
                    if (s.AllIn) col = SalvoColors.Accent;
                    break;
                case SalvoRoomPhase.Grace: big = "..."; small = "WAITING FOR THE GUNNERS"; col = SalvoColors.Warn; break;
                case SalvoRoomPhase.Flying:
                    big = "FIRE"; small = _roundOverAt > 0f ? "ROUND OVER" : "SHELLS IN THE AIR"; col = SalvoColors.Accent;
                    break;
                case SalvoRoomPhase.Shop: big = "SHOP"; small = "BETWEEN ROUNDS"; break;
                case SalvoRoomPhase.Over: big = "OVER"; break;
                default: big = ""; break;
            }
            _ui.FillRect(new Vector2(cx - 190f, y - 10f), new Vector2(cx + 190f, y + 74f), NeonPalette.WithAlpha(SalvoColors.Panel, 0.75f));
            _ui.Text(big, new Vector2(cx, y + 26f), 42f, col, TextAlign.Center, 0f);
            Fitted(small, new Vector2(cx, y - 2f), 18f, 370f, s.AllIn ? SalvoColors.Accent : SalvoColors.InkDim);

            // Wind: an arrow and its strength.
            float wx = cx + 350f, wy = y + 40f;
            float wind = s.Wind;
            _ui.Text("WIND", new Vector2(wx, wy + 16f), 18f, SalvoColors.InkDim, TextAlign.Center, 0f);
            float len = 20f + Mathf.Abs(wind) * 9f;
            float dir = Mathf.Sign(wind == 0f ? 1f : wind);
            if (Mathf.Abs(wind) < 0.05f) _ui.Text("CALM", new Vector2(wx, wy - 14f), 18f, SalvoColors.Ink, TextAlign.Center, 0f);
            else
            {
                Vector2 a = new Vector2(wx - dir * len * 0.5f, wy - 6f), b = new Vector2(wx + dir * len * 0.5f, wy - 6f);
                _ui.Line(a, b, 5f, SalvoColors.Ink, 0f);
                _ui.FillPolygon(new[] { b + new Vector2(dir * 12f, 0f), b + new Vector2(0f, 9f), b + new Vector2(0f, -9f) }, SalvoColors.Ink);
                _ui.Text(Mathf.Abs(wind).ToString("0.0"), new Vector2(wx, wy - 40f), 18f, SalvoColors.Ink, TextAlign.Center, 0f);
            }

            // Round and wins on the left, money on the right.
            int limit = _game.Mirror?.Match.Config.TurnLimit ?? 0;
            bool last = limit > 0 && s.Turn > limit - 5 && s.Phase != SalvoRoomPhase.Shop && s.Phase != SalvoRoomPhase.Over;
            // The state counts a round as done the moment its last volley fires: until the shells land, the header doesn't let on.
            int shownRound = s.Phase == SalvoRoomPhase.Flying && _game.Mirror != null ? _game.Mirror.Round.Round : s.Round;
            int kept = s.Phase == SalvoRoomPhase.Flying && _roundOverAt < 0f && s.RoundWinners.Length >= shownRound ? s.RoundWinners[s.RoundWinners.Length - 1] : -1;
            string round = s.Round > 0 ? $"ROUND {shownRound}{(s.BestOf > 1 ? "  ·  BEST OF " + s.BestOf : "")}" : "";
            if (s.Round > 0 && s.Turn > 0 && s.Phase != SalvoRoomPhase.Shop)
                round += $"  ·  VOLLEY {s.Turn}{(limit > 0 ? " / " + limit : "")}" + (last ? s.Turn >= limit ? "  ·  LAST VOLLEY: MOST HEALTH WINS" : "  ·  MOST HEALTH WINS AT " + limit : "");
            _ui.Text(round, new Vector2(20f, MapH + 66f), 20f, last ? SalvoColors.Warn : SalvoColors.Ink, TextAlign.Left, 0f);
            _ui.Text($"F9 CAMERA: {(_follow ? "FOLLOW" : "WHOLE MAP")}  ·  F10 SOUND: {(_muted ? "OFF" : "ON")}  ·  ESC MENU", new Vector2(20f, MapH + 8f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            if (s.BestOf > 1)
            {
                string wins = "";
                for (int i = 0; i < s.Players.Length; i++)
                {
                    SalvoPlayerInfo p = s.Players[i];
                    bool wonThis = kept >= 0 && (p.Team < 0 ? i : p.Team) == kept;
                    wins += $"{p.Name.ToUpperInvariant()} {p.Wins - (wonThis ? 1 : 0)}   ";
                }
                _ui.Text(Fit("WINS  " + wins, 18f, 960f), new Vector2(20f, MapH + 37f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            }
            if (_game.Me >= 0 && _game.Me < s.Players.Length)
            {
                _ui.Text("$" + s.Players[_game.Me].Money, new Vector2(MapW - 20f, MapH + 66f), 22f, SalvoColors.Accent, TextAlign.Right, 0f);
                string gun = SalvoGame.GunnerTitle(s.Players[_game.Me].Gunner).ToUpperInvariant();
                _ui.Text("YOUR GUNNER: " + gun, new Vector2(MapW - 20f, MapH + 37f), 18f, SalvoColors.InkDim, TextAlign.Right, 0f);
            }
            else _ui.Text("WATCHING", new Vector2(MapW - 20f, MapH + 66f), 20f, SalvoColors.InkDim, TextAlign.Right, 0f);
        }

        // ------------------------------------------------------------ bottom panel

        private void DrawBottomPanel(SalvoStateInfo s, SalvoMirror m)
        {
            Rect panel = new Rect(0f, -PanelH, MapW, PanelH - 6f);
            _ui.FillRect(panel.min, panel.max, NeonPalette.WithAlpha(SalvoColors.Panel, 0.96f));
            _ui.FillRect(new Vector2(0f, -8f), new Vector2(MapW, -6f), SalvoColors.PanelEdge);

            // Left: the aim, the radio, what's going on, and the order box.
            const float lx = 20f, lw = 870f;
            bool mine = s.Me >= 0 && m != null && s.Me < m.Match.Cannons.Count;
            bool standing = mine && m.Match.Cannons[s.Me].Alive;
            if (standing && s.Phase != SalvoRoomPhase.Shop)
            {
                _ui.Text($"AIM  {s.MyAngle:0} DEG  ·  {s.MyPower:0}% POWER", new Vector2(lx, -42f), 24f, SalvoColors.Of(s.Me), TextAlign.Left, 0f);
                SalvoOrder was = m.Match.Cannons[s.Me].LastOrder;
                if (was.Fire && SalvoItems.IsShot(was.Item) && (Mathf.Abs(was.Angle - s.MyAngle) > 0.5f || Mathf.Abs(was.Power - s.MyPower) > 0.5f))
                    _ui.Text($"LAST SHOT  {was.Angle:0} DEG  ·  {was.Power:0}%", new Vector2(lx + lw, -40f), 18f, SalvoColors.InkDim, TextAlign.Right, 0f);
            }
            else _ui.Text("RADIO", new Vector2(lx, -40f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);

            // The newest radio lines, wrapped, as many as fit.
            const int rows = 4;
            int row = rows;
            List<SalvoLogLine> radio = _game.Radio;
            for (int i = radio.Count - 1; i >= 0 && row > 0; i--)
            {
                SalvoLogLine l = radio[i];
                List<string> lines = Wrap(l.Text, 18f, lw);
                if (lines.Count > row) break;
                row -= lines.Count;
                for (int k = 0; k < lines.Count; k++)
                    _ui.Text(lines[k], new Vector2(lx, -76f - (row + k) * 27f), 18f, l.Dim ? SalvoColors.InkDim : l.Cannon >= 0 ? SalvoColors.Of(l.Cannon) : SalvoColors.Ink, TextAlign.Left, 0f);
            }

            (string state, Color stateColor) = OrderState(s, m, standing);
            _ui.Text(Fit(state, 18f, lw), new Vector2(lx, -202f), 18f, stateColor, TextAlign.Left, 0f);

            Rect box = new Rect(lx, -PanelH + 20f, lw - 190f, 56f);
            if (_game.CanSkip)
                Button(new Rect(lx, box.yMin, lw, box.height), "SKIP TO THE RESULT  (ENTER)", SalvoColors.Accent, true, _game.Skip, 20f, main: true);
            else
            {
                bool speak = _game.CanSpeak;
                _ui.FillRect(box.min, box.max, speak ? new Color(0.13f, 0.11f, 0.2f) : new Color(0.09f, 0.08f, 0.13f));
                Frame(_ui, box, speak ? SalvoColors.Accent : SalvoColors.PanelEdge, 2f);
                Vector2 at = new Vector2(box.xMin + 14f, box.center.y - 8f);
                if (Talking) _ui.Text(Fit(_voiceFinishing ? "GOT IT..." : string.IsNullOrEmpty(_voicePartial) ? "LISTENING..." : _voicePartial, 18f, box.width - 28f), at, 18f, SalvoColors.Good, TextAlign.Left, 0f);
                else if (speak && _input.Length > 0) DrawTyped(at, box.width - 28f);
                else
                {
                    string prompt = speak ? "TYPE AN ORDER: \"A BIT MORE POWER\"" : _game.Me < 0 ? "YOU ARE WATCHING" : s.Phase == SalvoRoomPhase.Shop ? "THE SHOP IS OPEN" : s.Phase == SalvoRoomPhase.Over ? "THE SERIES IS OVER" : mine && !standing ? "YOUR CANNON IS OUT THIS ROUND" : "WAIT FOR THE SHOT CLOCK";
                    _ui.Text(Fit(prompt, 18f, box.width - 28f), at, 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
                }
                Button(new Rect(box.xMax + 10f, box.yMin, 180f, box.height), _voiceHeld ? "LET GO: SEND" : "TALK (TAB)", SalvoColors.Good, speak || Talking, () => _talkPress = true, 18f, Talking);
            }

            // The weapon picker (middle).
            const float px = 920f, bw = 116f, bh = 262f;
            for (int i = 0; i < PickerItems.Length; i++)
            {
                SalvoItem item = PickerItems[i];
                int count = item == SalvoItem.Basic ? -1 : (s.Me >= 0 && s.Me < s.Players.Length ? s.Players[s.Me].Items[(int)item] : 0);
                bool have = item == SalvoItem.Basic || count > 0;
                bool picked = s.Me >= 0 && s.MyItem == item;
                Rect r = new Rect(px + i * (bw + 8f), -PanelH + 20f, bw, bh);
                SalvoItem it = item;
                bool over = have && standing && s.Phase == SalvoRoomPhase.Clock && Hot(r, () => _game.PickItem(it));
                _ui.FillRect(r.min, r.max, picked || over ? NeonPalette.WithAlpha(SalvoColors.Accent, over ? 0.32f : 0.22f) : new Color(0.1f, 0.09f, 0.16f));
                Frame(_ui, r, picked || over ? SalvoColors.Accent : SalvoColors.PanelEdge, picked ? 4f : over ? 3f : 1.5f);
                Color ink = have ? SalvoColors.Ink : SalvoColors.Disabled;
                _ui.Text("F" + (i + 1), new Vector2(r.xMin + 10f, r.yMax - 30f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
                DrawItemIcon(_ui, item, new Vector2(r.center.x, r.yMax - 92f), ink);
                string[] name = SalvoGame.ItemName(item).Split(' ');
                for (int k = 0; k < name.Length; k++) Fitted(name[k], new Vector2(r.center.x, r.yMin + 92f - k * 28f), 18f, bw - 8f, ink);
                _ui.Text(count < 0 ? "ALWAYS" : "x" + count, new Vector2(r.center.x, r.yMin + 20f), 18f, have ? SalvoColors.Accent : SalvoColors.Disabled, TextAlign.Center, 0f);
            }

            // The volley feed (right): what everyone said, once the volley fired.
            const float fx = 1925f;
            _ui.Text("LAST VOLLEY", new Vector2(fx, -40f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            List<SalvoLogLine> feed = _game.Feed;
            const int feedRows = 8;
            int up = feedRows;
            var shown = new List<(List<string> Lines, SalvoLogLine Line)>();
            for (int i = feed.Count - 1; i >= 0; i--)
            {
                List<string> lines = Wrap(feed[i].Text.Trim(), 18f, MapW - fx - 20f);
                if (lines.Count > up) break;
                up -= lines.Count;
                shown.Add((lines, feed[i]));
            }
            float fy = -74f;
            for (int i = shown.Count - 1; i >= 0; i--)
                foreach (string line in shown[i].Lines)
                {
                    _ui.Text(line, new Vector2(fx, fy), 18f, shown[i].Line.Dim ? SalvoColors.InkDim : SalvoColors.Of(shown[i].Line.Cannon), TextAlign.Left, 0f);
                    fy -= 27f;
                }
        }

        /// <summary>One line on where the player's order stands.</summary>
        private (string, Color) OrderState(SalvoStateInfo s, SalvoMirror m, bool standing)
        {
            if (!standing || s.Phase != SalvoRoomPhase.Clock) return ("", SalvoColors.InkDim);
            if (Talking || _input.Length > 0) return ("THE VOLLEY WAITS WHILE YOU " + (Talking ? "TALK" : "TYPE"), SalvoColors.InkDim);
            switch (s.MyItem)
            {
                case SalvoItem.RepairKit: return ("WILL USE THE REPAIR KIT INSTEAD OF A SHOT  ·  F1 TO SHOOT", SalvoColors.Good);
                case SalvoItem.Digout: return ("WILL DIG OUT INSTEAD OF A SHOT  ·  F1 TO SHOOT", SalvoColors.Good);
                case SalvoItem.DirtWall: return ($"WILL RAISE A WALL ON YOUR {(s.MyAngle <= 90f ? "RIGHT" : "LEFT")}  ·  F1 TO SHOOT", SalvoColors.Good);
            }
            if (m.Match.Cannons[s.Me].Buried) return ("YOU'RE BURIED: A SHOT ONLY DIGS YOU OUT A LITTLE", SalvoColors.Warn);
            if (s.AllIn) return ("ALL ORDERS IN: FIRING. SAY MORE TO CHANGE YOURS.", SalvoColors.Accent);
            if (!s.Players[s.Me].Ordered) return ("", SalvoColors.InkDim);
            bool others = false;
            for (int i = 0; i < s.Players.Length; i++)
                others |= i != s.Me && !s.Players[i].Computer && s.Players[i].Connected && !s.Players[i].Ordered && i < m.Match.Cannons.Count && m.Match.Cannons[i].Alive;
            return (others ? "YOUR ORDER'S IN  ·  WAITING FOR THE OTHERS" : "WAITING FOR THE GUNNER", SalvoColors.InkDim);
        }

        /// <summary>The order being typed: the part around the caret that fits, and the caret.</summary>
        private void DrawTyped(Vector2 at, float width)
        {
            string text = _input.ToString();
            int caret = Mathf.Clamp(_caret, 0, text.Length), from = 0;
            while (from < caret && SdfFont.Measure(text.Substring(from, caret - from), 18f) > width - 12f) from++;
            int n = text.Length - from;
            while (n > 0 && SdfFont.Measure(text.Substring(from, n), 18f) > width) n--;
            _ui.Text(text.Substring(from, n), at, 18f, SalvoColors.Ink, TextAlign.Left, 0f);
            if ((int)(Now * 2f) % 2 != 0) return;
            float x = at.x + SdfFont.Measure(text.Substring(from, caret - from), 18f) + 1f;
            _ui.FillRect(new Vector2(x, at.y - 5f), new Vector2(x + 2.5f, at.y + 23f), SalvoColors.Accent);
        }

        /// <summary>A small picture of an item for the picker and shop.</summary>
        private static void DrawItemIcon(NeonCanvas c, SalvoItem item, Vector2 at, Color col)
        {
            switch (item)
            {
                case SalvoItem.Basic: c.FillCircle(at, 8f, col, 16); break;
                case SalvoItem.Heavy: c.FillCircle(at, 12f, col, 18); break;
                case SalvoItem.Nuke: c.FillCircle(at, 15f, col, 20); c.FillCircle(at, 6f, SalvoColors.Bad, 12); break;
                case SalvoItem.Cluster:
                    for (int k = 0; k < 5; k++) c.FillCircle(at + NeonCanvas.Dir(90f + k * 72f) * 11f, 5f, col, 10);
                    break;
                case SalvoItem.DirtBall: c.FillCircle(at, 11f, SalvoColors.Dirt, 16); break;
                case SalvoItem.DirtWall: c.FillRect(at + new Vector2(-6f, -16f), at + new Vector2(6f, 16f), SalvoColors.Dirt); break;
                case SalvoItem.RepairKit:
                    c.FillRect(at + new Vector2(-14f, -4f), at + new Vector2(14f, 4f), SalvoColors.Good);
                    c.FillRect(at + new Vector2(-4f, -14f), at + new Vector2(4f, 14f), SalvoColors.Good);
                    break;
                case SalvoItem.Digout: c.Line(at + new Vector2(-12f, -12f), at + new Vector2(10f, 10f), 5f, col, 0f); c.FillRect(at + new Vector2(6f, 6f), at + new Vector2(16f, 16f), col); break;
                case SalvoItem.Parachute: c.FillSector(at, 16f, 0f, 180f, col, col, 16); c.Line(at, at + new Vector2(0f, -14f), 2f, col, 0f); break;
                case SalvoItem.LightShield: c.Circle(at, 14f, 3f, SalvoColors.Cannons[0], 0f, 24); break;
                case SalvoItem.HeavyShield: c.Circle(at, 14f, 6f, SalvoColors.Cannons[0], 0f, 24); break;
            }
        }

        // ------------------------------------------------------------ shop and results

        private void DrawShop(SalvoStateInfo s)
        {
            Vector2 c = new Vector2(MapW * 0.5f, 470f);
            Rect r = new Rect(c.x - 820f, c.y - 330f, 1640f, 735f);
            PanelBox(r);
            int me = s.Me;
            string title = s.Round > 0 && s.RoundWinners.Length > 0 ? RoundLine(s, s.RoundWinners.Length - 1) : "BEFORE THE FIRST ROUND";
            _ui.Text("SHOP", new Vector2(c.x, r.yMax - 52f), 36f, SalvoColors.Accent, TextAlign.Center, 0f);
            _ui.Text(title, new Vector2(c.x, r.yMax - 88f), 20f, SalvoColors.Ink, TextAlign.Center, 0f);
            if (me < 0 || me >= s.Players.Length)
            {
                _ui.Text("THE PLAYERS ARE SHOPPING", new Vector2(c.x, c.y), 22f, SalvoColors.InkDim, TextAlign.Center, 0f);
                return;
            }
            SalvoPlayerInfo p = s.Players[me];
            var cfg = new SalvoConfig();
            _ui.Text($"YOUR MONEY  ${p.Money}", new Vector2(r.xMin + 40f, r.yMax - 52f), 22f, SalvoColors.Accent, TextAlign.Left, 0f);
            if (p.Shield > 0f) _ui.Text($"SHIELD FOR THE ROUND: {p.Shield:0}", new Vector2(r.xMax - 40f, r.yMax - 52f), 18f, SalvoColors.Cannons[0], TextAlign.Right, 0f);
            if (s.RoundWinners.Length > 0)
                _ui.Text($"EARNED ${p.PaidDamage + p.PaidKills + p.PaidSurvival}:  DAMAGE {p.PaidDamage}  ·  KNOCKOUTS {p.PaidKills}  ·  SURVIVED {p.PaidSurvival}",
                    new Vector2(c.x, r.yMax - 120f), 20f, SalvoColors.Accent, TextAlign.Center, 0f);
            for (int i = 0; i < ShopItems.Length; i++)
            {
                SalvoItem item = ShopItems[i];
                int col = i % 2, row = i / 2;
                Rect b = new Rect(r.xMin + 40f + col * 790f, r.yMax - 228f - row * 90f, 770f, 78f);
                _ui.FillRect(b.min, b.max, new Color(0.1f, 0.09f, 0.16f));
                Frame(_ui, b, SalvoColors.PanelEdge, 1.5f);
                DrawItemIcon(_ui, item, new Vector2(b.xMin + 44f, b.center.y), SalvoColors.Ink);
                _ui.Text(SalvoGame.ItemName(item), new Vector2(b.xMin + 90f, b.center.y + 6f), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
                _ui.Text(Fit(ItemBlurb(item), 18f, 400f), new Vector2(b.xMin + 90f, b.center.y - 24f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
                bool shield = item == SalvoItem.LightShield || item == SalvoItem.HeavyShield;
                string owned = shield ? "" : "OWN " + p.Items[(int)item];
                _ui.Text(owned, new Vector2(b.xMin + 490f, b.center.y + 6f), 18f, SalvoColors.InkDim, TextAlign.Right, 0f);
                int price = cfg.Price(item);
                SalvoItem it = item;
                bool got = item == SalvoItem.LightShield ? p.Shield >= cfg.LightShield : item == SalvoItem.HeavyShield ? p.Shield >= cfg.HeavyShield : p.Items[(int)item] >= cfg.MaxStack;
                Button(new Rect(b.xMax - 260f, b.yMin + 14f, 240f, 50f), got ? shield ? "OWNED" : "FULL" : "BUY  $" + price, SalvoColors.Accent, !got && p.Money >= price, () => _game.Buy(it), 18f);
            }
            // Who's ready (online), and the button that ends shopping.
            float wy = r.yMin + 40f;
            string others = "";
            for (int i = 0; i < s.Players.Length; i++)
                if (i != me && !s.Players[i].Computer) others += s.Players[i].Name.ToUpperInvariant() + (s.Players[i].Ready ? " READY   " : " SHOPPING   ");
            if (others.Length > 0) _ui.Text(Fit(others, 18f, 560f), new Vector2(r.xMin + 40f, wy), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            if (_game.Online && ClockLeft > 0f) _ui.Text($"SHOP CLOSES IN {Mathf.CeilToInt(ClockLeft)} S", new Vector2(c.x, wy), 18f, SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(r.xMax - 340f, r.yMin + 20f, 300f, 60f), p.Ready ? "WAITING..." : "READY  (ENTER)", SalvoColors.Good, true, () => _game.SetReady(!p.Ready), 20f, p.Ready, main: true);
        }

        /// <summary>"ROUND 2: BLUE WON" for a finished round.</summary>
        private static string RoundLine(SalvoStateInfo s, int round)
        {
            int w = s.RoundWinners[round];
            return $"ROUND {round + 1}: " + (w < 0 ? "A DRAW" : WinnerName(s, w) + " WON") + (round < s.RoundLimits.Length && s.RoundLimits[round] == 1 ? " ON HEALTH (OUT OF VOLLEYS)" : w < 0 ? "" : ", LAST STANDING");
        }

        /// <summary>A winning team's name: its players' names (a cannon index in free-for-all).</summary>
        private static string WinnerName(SalvoStateInfo s, int team)
        {
            var names = new List<string>();
            for (int i = 0; i < s.Players.Length; i++)
                if ((s.Players[i].Team < 0 ? i : s.Players[i].Team) == team) names.Add(s.Players[i].Name.ToUpperInvariant());
            return names.Count > 0 ? string.Join(" & ", names) : "TEAM " + team;
        }

        private void DrawOver(SalvoStateInfo s)
        {
            Vector2 c = new Vector2(MapW * 0.5f, 500f);
            Rect r = new Rect(c.x - 780f, c.y - 320f, 1560f, 640f);
            PanelBox(r, 0.96f);
            bool won = s.Winner >= 0 && s.Me >= 0 && s.Me < s.Players.Length && (s.Players[s.Me].Team < 0 ? s.Me : s.Players[s.Me].Team) == s.Winner;
            string head = s.Winner < 0 ? "A DRAW" : won ? "YOU WIN" : WinnerName(s, s.Winner) + " WINS";
            Fitted(head, new Vector2(c.x, r.yMax - 90f), 52f, r.width - 80f, won ? SalvoColors.Good : SalvoColors.Accent);
            float y = r.yMax - 160f;
            _ui.Text("ROUNDS", new Vector2(r.xMin + 40f, y), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            for (int i = 0; i < s.RoundWinners.Length && i < 7; i++)
                foreach (string line in Wrap(RoundLine(s, i), 18f, 600f))
                {
                    y -= 30f;
                    _ui.Text(line, new Vector2(r.xMin + 40f, y), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
                }
            // How everyone shot.
            float tx = c.x - 100f;
            y = r.yMax - 160f;
            float[] cols = { tx + 480f, tx + 580f, tx + 840f };
            string[] heads = { "DAMAGE", "KOS", "SHOTS THAT HIT" };
            _ui.Text("CANNON", new Vector2(tx, y), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            for (int k = 0; k < 3; k++) _ui.Text(heads[k], new Vector2(cols[k], y), 18f, SalvoColors.InkDim, TextAlign.Right, 0f);
            for (int i = 0; i < s.Players.Length; i++)
            {
                SalvoPlayerInfo p = s.Players[i];
                y -= 40f;
                _ui.Text(Fit(Named(p.Name, i == s.Me), 20f, 340f), new Vector2(tx, y), 20f, SalvoColors.Of(i), TextAlign.Left, 0f);
                _ui.Text(p.Damage.ToString(), new Vector2(cols[0], y), 20f, SalvoColors.Ink, TextAlign.Right, 0f);
                _ui.Text(p.Kills.ToString(), new Vector2(cols[1], y), 20f, SalvoColors.Ink, TextAlign.Right, 0f);
                _ui.Text(p.Shots == 0 ? "-" : $"{p.Hits} OF {p.Shots}  ({100f * p.Hits / p.Shots:0}%)", new Vector2(cols[2], y), 20f, SalvoColors.Ink, TextAlign.Right, 0f);
            }
            if (_game is SalvoLocalGame)
            {
                Button(new Rect(c.x - 320f, r.yMin + 30f, 300f, 64f), "PLAY AGAIN", SalvoColors.Good, true, StartLocal, 22f, main: true);
                Button(new Rect(c.x + 20f, r.yMin + 30f, 300f, 64f), "SETUP", SalvoColors.InkDim, true, () => { EndGame(); _screen = Screen.LocalSetup; }, 20f);
            }
            else Button(new Rect(c.x - 150f, r.yMin + 30f, 300f, 64f), "BACK TO THE ROOM", SalvoColors.Accent, true, () => _overSeen = true, 20f, main: true);
        }
    }
}
