using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The order bar (designer 2026-12-16): a full-width strip under the arena while you coach a robot in a match
    /// (offline: the cyan robot; online: your seat's robot; nobody else gets one). Big buttons with hotkeys set one live
    /// order each, instantly and without an AI call: ATTITUDE, COVER, TARGET, PICKUPS (+ RETREAT NOW), and the ability
    /// picked before the match. Presses share the order cooldown with typed orders; the ability has no cooldown, one use.
    /// Online only your own bar is drawn and nothing on the shared view shows which button you pressed.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        /// <summary>Extra world height under the arena that the camera frames while the bar is up.</summary>
        // Two rows since the energy/repair/zone/mine/drone buttons (designer 2026-12-16; layout my call, flagged):
        // row 1 the orders and the ability, row 2 ArenaViewer.Decisions.cs.
        private const float BarSpace = 162f;
        private const float BarTop = -8f, BarBottom = -176f;
        private const float BarButtonTop = -34f, BarButtonBottom = -88f;
        private const float Bar2ButtonTop = -110f, Bar2ButtonBottom = -164f;
        private const float BarStatusWidth = 112f;

        private sealed class BarButton
        {
            public string Label;
            public OrderButton Order;
            public string Key;
            public int Group;
        }

        private static readonly string[] BarGroups = { "ATTITUDE", "COVER", "TARGET", "PICKUPS", "ABILITY" };

        // Hotkeys (my call, flagged): 1-0 then Q W E for the orders, F for the ability. None of these are bound in a match,
        // and they're only read while the order line is closed (so number keys type into it when it's open).
        private readonly BarButton[] _barButtons =
        {
            new BarButton { Label = "AGGRESSIVE", Order = OrderButton.Aggressive, Key = "1", Group = 0 },
            new BarButton { Label = "BALANCED", Order = OrderButton.Balanced, Key = "2", Group = 0 },
            new BarButton { Label = "TIMID", Order = OrderButton.Timid, Key = "3", Group = 0 },
            new BarButton { Label = "HUG COVER", Order = OrderButton.HugCover, Key = "4", Group = 1 },
            new BarButton { Label = "FIGHT IN OPEN", Order = OrderButton.FightInOpen, Key = "5", Group = 1 },
            new BarButton { Label = "BLAST COVER", Order = OrderButton.BlastCover, Key = "6", Group = 1 },
            new BarButton { Label = "REAR", Order = OrderButton.TargetRear, Key = "7", Group = 2 },
            new BarButton { Label = "LEFT TREAD", Order = OrderButton.TargetLeftTread, Key = "8", Group = 2 },
            new BarButton { Label = "RIGHT TREAD", Order = OrderButton.TargetRightTread, Key = "9", Group = 2 },
            new BarButton { Label = "GUN", Order = OrderButton.TargetGun, Key = "0", Group = 2 },
            new BarButton { Label = "CHASE", Order = OrderButton.ChasePickups, Key = "Q", Group = 3 },
            new BarButton { Label = "IGNORE", Order = OrderButton.IgnorePickups, Key = "W", Group = 3 },
            new BarButton { Label = "RETREAT NOW", Order = OrderButton.RetreatNow, Key = "E", Group = 3 },
        };

        private readonly List<(Rect rect, Action action)> _barHits = new List<(Rect, Action)>();
        /// <summary>Unscaled time of the last press per button (a short flash on the button you pressed).</summary>
        private readonly float[] _barPressedAt = new float[16];
        private float _abilityPressedAt = -99f;

        /// <summary>
        /// The robot whose bar is shown, or -1 for none: offline the cyan robot of a match from the setup screen,
        /// online your seat's robot while the match is on screen. Watchers, the title demo and the room screen get no bar.
        /// </summary>
        private int BarRobot
        {
            get
            {
                if (_match == null || _coachOpen || _inSetup) return -1;
                if (_screen == NetScreen.None) return _match.Robots.Count > 0 ? HumanRobot : -1;
                if (Online && !_roomScreenOverMatch && _myRobot >= 0 && _myRobot < _match.Robots.Count) return _myRobot;
                return -1;
            }
        }

        /// <summary>Offline single player coaches the cyan robot (my call, flagged); every other robot is CPU-coached.</summary>
        private const int HumanRobot = 0;

        private float BarExtraHeight => BarRobot >= 0 ? BarSpace : 0f;

        /// <summary>
        /// Offline, only your own robot's orders are shown (corner text, compact panels, feed): the computer coaches press
        /// buttons too and those stay hidden (my call, flagged: this also hides typed orders you Tab over to another robot).
        /// Online the existing rules apply (others' orders are blanked by the server).
        /// </summary>
        private bool OrdersVisible(int robot) => Online || (_screen == NetScreen.None && robot == HumanRobot);

        // ------------------------------------------------------------ input

        /// <summary>Bar hotkeys and clicks. Call only while the order line is closed.</summary>
        private void UpdateBar()
        {
            int robot = BarRobot;
            if (_orderOpen || _voiceHeld || _voiceFinishing) return;
            Keyboard k = Keyboard.current;
            if (k != null && robot >= 0 && !KeysQuiet)
            {
                for (int i = 0; i < _barButtons.Length; i++)
                    if (BarKeyPressed(k, i)) PressBar(i);
                if (k.fKey.wasPressedThisFrame) PressAbility();
                UpdateDecisionKeys(k);
            }
            ClickBar();
        }

        /// <summary>Clicks on the bar, and on the MENU button over the arena.</summary>
        private void ClickBar()
        {
            Mouse m = Mouse.current;
            if (m != null && m.leftButton.wasPressedThisFrame)
            {
                Vector2 at = _cam.ScreenToWorldPoint(m.position.ReadValue());
                foreach ((Rect rect, Action action) in _barHits.ToArray())
                {
                    if (!rect.Contains(at)) continue;
                    action();
                    break;
                }
            }
        }

        private static bool BarKeyPressed(Keyboard k, int i)
        {
            switch (i)
            {
                case 0: return k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame;
                case 1: return k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame;
                case 2: return k.digit3Key.wasPressedThisFrame || k.numpad3Key.wasPressedThisFrame;
                case 3: return k.digit4Key.wasPressedThisFrame || k.numpad4Key.wasPressedThisFrame;
                case 4: return k.digit5Key.wasPressedThisFrame || k.numpad5Key.wasPressedThisFrame;
                case 5: return k.digit6Key.wasPressedThisFrame || k.numpad6Key.wasPressedThisFrame;
                case 6: return k.digit7Key.wasPressedThisFrame || k.numpad7Key.wasPressedThisFrame;
                case 7: return k.digit8Key.wasPressedThisFrame || k.numpad8Key.wasPressedThisFrame;
                case 8: return k.digit9Key.wasPressedThisFrame || k.numpad9Key.wasPressedThisFrame;
                case 9: return k.digit0Key.wasPressedThisFrame || k.numpad0Key.wasPressedThisFrame;
                case 10: return k.qKey.wasPressedThisFrame;
                case 11: return k.wKey.wasPressedThisFrame;
                case 12: return k.eKey.wasPressedThisFrame;
                default: return false;
            }
        }

        private void PressBar(int index)
        {
            int robot = BarRobot;
            if (robot < 0 || _match == null || _match.IsOver) return;
            OrderButton b = _barButtons[index].Order;
            if (_tutOn) { TutorPress(b, () => _barPressedAt[index] = Time.unscaledTime); return; }
            float wait = BarCooldownLeft(robot);
            if (wait > 0f) { Flash($"NEXT ORDER IN {wait:0.0} S"); return; }
            if (Online)
            {
                if (!CanOrderOnline || _net == null) return;
                _net.SendPressButton(b);
                // Grey the bar straight away; the server's answer sets the exact cooldown.
                _onlineCooldownUntil = _match.Time + _match.Config.OrderCooldownSeconds;
            }
            else
            {
                if (!_match.PressButton(robot, b, out wait))
                {
                    Flash(wait > 0f ? $"NEXT ORDER IN {wait:0.0} S" : "ORDER NOT GIVEN");
                    return;
                }
            }
            _barPressedAt[index] = Time.unscaledTime;
        }

        private void PressAbility()
        {
            int robot = BarRobot;
            if (robot < 0 || _match == null || _match.IsOver) return;
            if (_tutOn) { TutorAbility(); return; }
            AbilityType a = BarAbility(robot);
            if (a == AbilityType.None) { Flash("NO ABILITY THIS MATCH"); return; }
            if (BarAbilityUsed(robot)) { Flash($"{AbilityName(a)} ALREADY USED"); return; }
            if (Online)
            {
                // The used flag arrives with the next frames; don't send twice meanwhile.
                if (!CanOrderOnline || _net == null || Time.unscaledTime - _abilityPressedAt < 1f) return;
                _net.SendUseAbility();
            }
            else if (!_match.UseAbility(robot, out string reason))
            {
                Flash(string.IsNullOrEmpty(reason) ? $"{AbilityName(a)} NOT USED" : reason.ToUpperInvariant());
                return;
            }
            _abilityPressedAt = Time.unscaledTime;
        }

        /// <summary>Seconds until the bar robot may take another order (presses and typed orders share it).</summary>
        private float BarCooldownLeft(int robot)
        {
            if (_match == null) return 0f;
            // Online the server's OrdersState puts your robot's last order time into the mirror; the local guess covers the round trip.
            float cd = _match.OrderCooldownLeft(robot);
            return Online ? Mathf.Max(cd, _onlineCooldownUntil - _match.Time) : cd;
        }

        // ------------------------------------------------------------ state

        // Online the mirror knows your own pick (from the match start; the others' read None until fired).
        private AbilityType BarAbility(int robot) => _match.AbilityOf(robot);

        private bool BarAbilityUsed(int robot) => _match.AbilityUsed(robot);

        private float BarAbilityLeft(int robot) => _match.AbilityActiveLeft(robot);

        // ------------------------------------------------------------ drawing

        /// <summary>The bar under the arena (your own only).</summary>
        private void DrawBar()
        {
            _barHits.Clear();
            int robot = BarRobot;
            if (robot < 0) return;
            float w = _cfg.ArenaWidth;
            Color team = NeonPalette.Teams[robot];
            Robot r = _match.Robots[robot];
            bool live = !_match.IsOver && r.Alive;
            float cd = BarCooldownLeft(robot);
            float cdTotal = Mathf.Max(0.01f, _match.Config.OrderCooldownSeconds);
            bool ordersOn = live && cd <= 0f;

            _canvas.FillRect(new Vector2(0f, BarBottom), new Vector2(w, BarTop), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.55f));
            _canvas.Rect(new Vector2(0f, BarBottom), new Vector2(w, BarTop), 1.2f, NeonPalette.WithAlpha(team, 0.45f), 0.3f);

            // Status block: whose bar, and the shared order cooldown as a sweeping ring.
            float sx = 8f;
            Vector2 sc = new Vector2(sx + BarStatusWidth * 0.5f, -92f);
            _canvas.Text(RobotColorName(robot), new Vector2(sc.x, -30f), 10f, team, TextAlign.Center, 0.6f);
            _canvas.Text(Online ? "YOUR ORDERS" : "YOUR ROBOT", new Vector2(sc.x, -44f), 7f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            const float ring = 24f;
            if (!live)
            {
                _canvas.Circle(sc, ring, 1.4f, NeonPalette.WithAlpha(NeonPalette.Dead, 0.6f), 0.2f, 40);
                _canvas.Text(_match.IsOver ? "OVER" : "OUT", sc + new Vector2(0f, -4f), 8f, NeonPalette.Dead, TextAlign.Center, 0.2f);
            }
            else if (cd > 0f)
            {
                float frac = Mathf.Clamp01(cd / cdTotal);
                _canvas.Circle(sc, ring, 1f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.2f), 0f, 40);
                _canvas.Arc(sc, ring, 90f, 90f + 360f * frac, 3f, NeonPalette.Amber, 0.8f, 40);
                _canvas.Text($"{cd:0.0}", sc + new Vector2(0f, -5f), 11f, NeonPalette.Amber, TextAlign.Center, 0.5f);
                _canvas.Text("NEXT ORDER", sc + new Vector2(0f, -ring - 12f), 6.5f, NeonPalette.Amber, TextAlign.Center, 0.1f);
            }
            else
            {
                _canvas.Circle(sc, ring, 2f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.8f), 0.6f, 40);
                _canvas.Text("READY", sc + new Vector2(0f, -4f), 8f, NeonPalette.Energy, TextAlign.Center, 0.4f);
            }

            // Button widths: 13 order buttons plus an ability button 1.5 wide, groups spaced apart.
            const float pad = 8f, inner = 6f, groupGap = 16f;
            float x0 = sx + BarStatusWidth + 10f;
            float avail = w - pad - x0 - groupGap * 4f - inner * 9f;
            float bw = avail / 14.5f;
            CoachOrders orders = r.Orders; // online: your own robot's, from the server's OrdersState

            float x = x0;
            int group = -1;
            float groupStart = x;
            for (int i = 0; i < _barButtons.Length; i++)
            {
                BarButton b = _barButtons[i];
                if (b.Group != group)
                {
                    if (group >= 0) { DrawGroupLabel(group, groupStart, x - inner); x += groupGap - inner; }
                    group = b.Group;
                    groupStart = x;
                }
                Rect rc = new Rect(x, BarButtonBottom, bw, BarButtonTop - BarButtonBottom);
                NoteTutorRect(b.Order, rc);
                bool active = OrderButtons.IsActive(orders, b.Order);
                DrawBarButton(rc, b.Label, b.Key, team, active, ordersOn, Time.unscaledTime - _barPressedAt[i]);
                if (live)
                {
                    int index = i;
                    _barHits.Add((rc, () => PressBar(index)));
                }
                x += bw + inner;
            }
            DrawGroupLabel(group, groupStart, x - inner);
            x += groupGap - inner;

            // Ability: one use, no cooldown.
            Rect ar = new Rect(x, BarButtonBottom, w - pad - x, BarButtonTop - BarButtonBottom);
            _tutAbilityRect = ar;
            DrawGroupLabel(4, ar.xMin, ar.xMax);
            DrawAbilityButton(ar, robot, live);
            if (live) _barHits.Add((ar, PressAbility));

            // Row 2: energy, repair, zone, mine, drone.
            DrawDecisionRow(robot, x0, w, team, live);

            // The cooldown also sweeps along the top of the order buttons.
            if (live && cd > 0f)
            {
                float frac = Mathf.Clamp01(cd / cdTotal);
                float x1 = ar.xMin - groupGap;
                _canvas.Line(new Vector2(x0, BarTop - 3f), new Vector2(x0 + (x1 - x0) * frac, BarTop - 3f), 2f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.6f);
            }
        }

        private void DrawGroupLabel(int group, float x0, float x1)
        {
            float y = BarButtonTop + 9f;
            _canvas.Text(BarGroups[group], new Vector2((x0 + x1) * 0.5f, y), 7.5f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            float tw = StrokeFont.Measure(BarGroups[group], 7.5f) * 0.5f + 6f;
            float cx = (x0 + x1) * 0.5f, ly = y + 3.5f;
            Color lc = NeonPalette.WithAlpha(NeonPalette.Border, 0.5f);
            if (cx - tw > x0 + 2f) _canvas.Line(new Vector2(x0 + 2f, ly), new Vector2(cx - tw, ly), 1f, lc, 0f);
            if (cx + tw < x1 - 2f) _canvas.Line(new Vector2(cx + tw, ly), new Vector2(x1 - 2f, ly), 1f, lc, 0f);
        }

        private void DrawBarButton(Rect r, string label, string key, Color team, bool active, bool enabled, float sincePress)
        {
            Color c = !enabled ? NeonPalette.Dead : active ? team : NeonPalette.Text;
            float flash = Mathf.Clamp01(1f - sincePress / 0.35f);
            float fill = active ? 0.16f : 0.04f;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(active && !enabled ? NeonPalette.Scale(team, 0.6f) : c, fill + 0.25f * flash));
            _canvas.Rect(r.min, r.max, active ? 2.4f : 1.3f, NeonPalette.WithAlpha(active ? team : c, active ? 1f : 0.6f), active ? 1.1f : 0.3f);
            _canvas.Text(key, new Vector2(r.xMin + 6f, r.yMax - 4f - StrokeFont.Size(7.5f)), 7.5f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.2f);
            if (active) _canvas.Text("ON", new Vector2(r.xMax - 6f, r.yMax - 4f - StrokeFont.Size(6.5f)), 6.5f, team, TextAlign.Right, 0.3f);
            DrawButtonLabel(r, label, active ? NeonPalette.Bright : c, active ? 0.8f : 0.4f);
        }

        /// <summary>A label centered in a button, split onto two lines if it doesn't fit on one.</summary>
        private void DrawButtonLabel(Rect r, string label, Color c, float glow, float yOffset = 0f)
        {
            float maxW = r.width - 12f;
            const float size = 10f;
            float cy = r.center.y - 6f + yOffset;
            if (StrokeFont.Measure(label, size) <= maxW || label.IndexOf(' ') < 0)
            {
                float s = Mathf.Min(size, maxW / Mathf.Max(1, label.Length));
                _canvas.Text(label, new Vector2(r.center.x, cy - s * 0.45f), s, c, TextAlign.Center, glow);
                return;
            }
            // Split at the space nearest the middle.
            int best = -1;
            for (int i = 0; i < label.Length; i++)
                if (label[i] == ' ' && (best < 0 || Mathf.Abs(i - label.Length / 2) < Mathf.Abs(best - label.Length / 2))) best = i;
            string a = label.Substring(0, best), b = label.Substring(best + 1);
            float s2 = Mathf.Min(size, maxW / Mathf.Max(1, Mathf.Max(a.Length, b.Length)));
            _canvas.Text(a, new Vector2(r.center.x, cy + s2 * 0.45f + 1f), s2, c, TextAlign.Center, glow);
            _canvas.Text(b, new Vector2(r.center.x, cy - s2 * 1.45f - 1f), s2, c, TextAlign.Center, glow);
        }

        private void DrawAbilityButton(Rect r, int robot, bool live)
        {
            AbilityType a = BarAbility(robot);
            bool used = BarAbilityUsed(robot);
            float left = BarAbilityLeft(robot);
            Color ac = AbilityColor(a);
            string state;
            Color c;
            if (a == AbilityType.None) { state = "NONE PICKED"; c = NeonPalette.Dead; }
            else if (left > 0f) { state = $"ACTIVE {left:0.0} S"; c = ac; }
            else if (used) { state = "USED"; c = NeonPalette.Dead; }
            else if (!live) { state = "READY"; c = NeonPalette.Dead; }
            else { state = "READY"; c = ac; }
            bool ready = live && a != AbilityType.None && !used;
            float pulse = left > 0f ? 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 8f) : 1f;
            float flash = Mathf.Clamp01(1f - (Time.unscaledTime - _abilityPressedAt) / 0.35f);
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, (ready ? 0.10f : left > 0f ? 0.14f * pulse : 0.03f) + 0.25f * flash));
            _canvas.Rect(r.min, r.max, ready || left > 0f ? 2.2f : 1.3f, NeonPalette.WithAlpha(c, (ready ? 0.95f : 0.6f) * pulse), ready ? 1f : 0.3f);
            _canvas.Text("F", new Vector2(r.xMin + 6f, r.yMax - 4f - StrokeFont.Size(7.5f)), 7.5f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.2f);
            _canvas.Text(a == AbilityType.None ? "NO ABILITY" : AbilityName(a), new Vector2(r.center.x, r.center.y + 2f), 11f, a == AbilityType.None || used && left <= 0f ? NeonPalette.Dead : NeonPalette.Bright, TextAlign.Center, ready ? 0.8f : 0.4f);
            _canvas.Text(state, new Vector2(r.center.x, r.yMin + 10f), 8f, c, TextAlign.Center, 0.4f);
            if (left > 0f)
            {
                float total = AbilityDuration(a);
                if (total > 0f)
                {
                    float frac = Mathf.Clamp01(left / total);
                    _canvas.FillRect(new Vector2(r.xMin + 4f, r.yMin + 3f), new Vector2(r.xMin + 4f + (r.width - 8f) * frac, r.yMin + 6f), NeonPalette.WithAlpha(ac, 0.9f));
                }
            }
        }
    }
}
