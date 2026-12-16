using System.Collections.Generic;
using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Live orders online (multiplayer phase 4). Each player orders only their own robot: T opens the order line, which
    /// slows the match to x0.25 for everyone out of that player's 10 s budget; holding V talks without slowing it. The
    /// server translates the words and answers this player only (designer 2026-12-16):
    /// - everyone sees "NAME IS GIVING ORDERS · SLOW-MO" while it's slowed;
    /// - your slow-mo budget is always shown in the HUD;
    /// - the order line always shows how many orders you have left this hour;
    /// - after the match every order is revealed on the room screen.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private int _myRobot = -1;
        private float _mySlowLeft, _mySlowBudget = 10f;
        private int _myOrdersLeft = -1, _myOrdersPerHour;
        private SlowMoInfo _slowMo = new SlowMoInfo();
        private bool _iHoldSlowMo;
        private bool _onlineOrderPending;
        private string _onlineOrdersSummary;
        private float _onlineCooldownUntil = -1f; // match time
        private List<OrderLogEntry> _lastMatchOrders = new List<OrderLogEntry>();

        /// <summary>A new server match: forget the last one's orders state.</summary>
        private void ResetOnlineOrders()
        {
            _myRobot = _mirror != null && _myUserId != null ? System.Array.IndexOf(_mirror.Start.Owners, _myUserId) : -1;
            _slowMo = new SlowMoInfo();
            _iHoldSlowMo = false;
            _onlineOrderPending = false;
            _onlineOrdersSummary = null;
            _onlineCooldownUntil = -1f;
            if (_myRobot >= 0) _orderSide = _myRobot;
        }

        /// <summary>Playback speed of a watched match: slowed while someone holds slow-mo.</summary>
        private float NetSpeed => _slowMo.On ? _slowMo.Factor : 1f;

        private bool CanOrderOnline => Online && _myRobot >= 0 && _match != null && !_match.IsOver;

        /// <summary>Keys during an online match (instead of the local match keys). Returns true if the room was left.</summary>
        private bool UpdateOnlineMatchKeys()
        {
            Keyboard k = Keyboard.current;
            if (CanOrderOnline) UpdateVoice();
            if (_orderOpen) { UpdateOrderLine(); return false; }
            if (k == null) return false;
            if (k.tKey.wasPressedThisFrame && CanOrderOnline) { OpenOrderLine(_myRobot); return false; }
            if (k.escapeKey.wasPressedThisFrame) { LeaveRoom(); return true; }
            if (CanOrderOnline) UpdateBar();
            return false;
        }

        /// <summary>The order line opened online: slow the match from this player's budget (typed orders only, not voice).</summary>
        private void StartOnlineSlowMo()
        {
            if (!Online || _iHoldSlowMo || _mySlowLeft <= 0f || _net == null) return;
            _net.Send(Codec.SlowMo(true));
            _iHoldSlowMo = true;
        }

        private void StopOnlineSlowMo()
        {
            if (!_iHoldSlowMo) return;
            _iHoldSlowMo = false;
            if (_net != null && _net.Connected) _net.Send(Codec.SlowMo(false));
        }

        private void SendOnlineOrder(string words)
        {
            if (!CanOrderOnline) { CloseOrderLine(); return; }
            if (_onlineOrderPending) { Flash("YOUR ROBOT IS STILL TAKING ITS LAST ORDERS"); return; }
            if (_myOrdersLeft == 0) { Flash("NO ORDERS LEFT THIS HOUR", 4f); return; }
            float wait = _onlineCooldownUntil - _match.Time;
            if (wait > 0f) { Flash($"NEXT ORDER IN {wait:0.0} S"); return; }
            _net.Send(Codec.Order(words));
            _onlineOrderPending = true;
            CloseOrderLine();
        }

        private void OnOnlineOrderReply(OrderReplyInfo r)
        {
            _onlineOrderPending = false;
            _myOrdersLeft = r.OrdersLeft;
            if (_match == null) return;
            if (r.Cooldown > 0f) _onlineCooldownUntil = _match.Time + r.Cooldown;
            if (!r.Ok)
            {
                Flash("ORDER NOT GIVEN: " + r.Error.ToUpperInvariant(), 4f);
                return;
            }
            _onlineOrdersSummary = r.Summary;
            ShowOrderAck(r.Robot, r.Reply, r.Milliseconds / 1000f);
        }

        /// <summary>The server's word on your robot's orders (after a button press or typed order, and on rejoining).</summary>
        private void OnOrdersState(OrdersStateInfo o)
        {
            if (o == null || _mirror == null) return;
            _mirror.ApplyOrders(o);
            if (o.Robot == _myRobot && o.Orders != null)
            {
                _onlineOrdersSummary = o.Orders.IsEmpty ? null : o.Orders.ToString();
                if (_match != null && _match == _mirror.Match && !float.IsInfinity(o.LastOrderTime))
                    _onlineCooldownUntil = o.LastOrderTime + _match.Config.OrderCooldownSeconds;
                // The energy and repair cooldowns: the server's times replace the local guesses made at the press.
                if (_match != null && _match == _mirror.Match)
                {
                    _onlineEnergyUntil = float.IsInfinity(o.LastEnergyTime) ? -1f : o.LastEnergyTime + _match.Config.EnergyCooldownSeconds;
                    _onlineRepairUntil = float.IsInfinity(o.LastRepairTime) ? -1f : o.LastRepairTime + _match.Config.RepairOrderCooldownSeconds;
                }
            }
        }

        private void OnPlayerStatus(PlayerStatusInfo s)
        {
            if (s.Robot >= 0) _myRobot = s.Robot;
            _mySlowLeft = s.SlowMoLeft;
            _mySlowBudget = s.SlowMoBudget > 0f ? s.SlowMoBudget : 10f;
            _myOrdersLeft = s.OrdersLeft;
            _myOrdersPerHour = s.OrdersPerHour;
            if (_mySlowLeft <= 0f) _iHoldSlowMo = false;
        }

        // ------------------------------------------------------------ drawing

        /// <summary>The slow-mo banner for everyone, and this player's slow-mo meter (always shown while playing).</summary>
        private void DrawOnlineOrdersHud(float w)
        {
            if (!Online) return;
            if (_slowMo.On)
            {
                string who = string.IsNullOrEmpty(_slowMo.Who) ? "SOMEONE" : _slowMo.Who.ToUpperInvariant();
                string verb = who.Contains(" AND ") ? "ARE" : "IS";
                _canvas.Text($"{who} {verb} GIVING ORDERS  ·  SLOW-MO", new Vector2(w * 0.5f, _cfg.ArenaHeight - 26f), 13f, NeonPalette.Amber, TextAlign.Center, 0.8f);
            }
            if (_myRobot < 0 || _myRobot >= _match.Robots.Count) return;

            bool left = _myRobot % 2 == 0;
            float y = _match.Robots.Count == 2 ? _cfg.ArenaHeight - 272f : _cfg.ArenaHeight - 248f;
            float barW = 160f, x0 = left ? 12f : w - 12f - barW;
            float frac = _mySlowBudget > 0f ? Mathf.Clamp01(_mySlowLeft / _mySlowBudget) : 0f;
            Color c = _mySlowLeft > 0f ? NeonPalette.Amber : NeonPalette.Dead;
            string label = _mySlowLeft > 0f ? $"SLOW-MO {_mySlowLeft:0.0} S" : "SLOW-MO USED UP";
            _canvas.Text(label, new Vector2(left ? x0 : x0 + barW, y + 9f), 7.5f, c, left ? TextAlign.Left : TextAlign.Right, 0.2f);
            _canvas.Rect(new Vector2(x0, y - 4f), new Vector2(x0 + barW, y + 2f), 1f, NeonPalette.WithAlpha(c, 0.6f), 0.2f);
            if (frac > 0f) _canvas.FillRect(new Vector2(x0, y - 4f), new Vector2(x0 + barW * frac, y + 2f), NeonPalette.WithAlpha(c, 0.85f));
        }

        /// <summary>The orders under a 1v1 corner panel online: your own only (opponents' stay private until the reveal).</summary>
        private bool OnlineOrdersLine(int robot, out string head, out string text)
        {
            head = text = null;
            if (robot != _myRobot) return false;
            float cd = _onlineCooldownUntil - _match.Time;
            head = _onlineOrderPending ? "ORDERS: SENDING" + new string('.', 1 + (int)(Time.unscaledTime * 3f) % 3)
                : cd > 0f ? $"ORDERS  ·  NEXT IN {cd:0.0}S" : "ORDERS";
            text = _onlineOrdersSummary;
            return _onlineOrdersSummary != null || _onlineOrderPending || cd > 0f;
        }

        /// <summary>Hint and counter on the order line while online.</summary>
        private string OnlineOrderHint()
        {
            string count = _myOrdersLeft < 0 ? "" : $"{_myOrdersLeft} ORDERS LEFT THIS HOUR  ·  ";
            if (_voiceHeld) return count + "LET GO OF V TO SEND";
            string slow = _iHoldSlowMo ? $"SLOW-MO FOR EVERYONE ({_mySlowLeft:0.0} S LEFT)" : _mySlowLeft > 0f ? "NOT SLOWED" : "NO SLOW-MO LEFT";
            return count + "ENTER SEND  ·  ESC CANCEL  ·  " + slow;
        }

        /// <summary>Every order of the last match (the latest few), revealed on the room screen.</summary>
        private void DrawOrderReveal(float cx, float top, int maxLines = 4)
        {
            if (_lastMatchOrders.Count == 0) return;
            _canvas.Text("ORDERS GIVEN LAST MATCH", new Vector2(cx, top), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            int shown = 0;
            for (int i = _lastMatchOrders.Count - 1; i >= 0 && shown < maxLines; i--, shown++)
            {
                OrderLogEntry e = _lastMatchOrders[i];
                Color c = e.Robot >= 0 && e.Robot < NeonPalette.Teams.Length ? NeonPalette.Teams[e.Robot] : NeonPalette.Text;
                string words = e.Words.Length > 60 ? e.Words.Substring(0, 60) + "..." : e.Words;
                _canvas.Text($"{FormatTime(e.Time)}  {e.Player.ToUpperInvariant()}: \"{words.ToUpperInvariant()}\"  →  {e.Summary}", new Vector2(cx, top - 14f - shown * 13f), 8f, c, TextAlign.Center, 0.2f);
            }
            if (_lastMatchOrders.Count > maxLines)
                _canvas.Text($"AND {_lastMatchOrders.Count - maxLines} EARLIER", new Vector2(cx, top - 14f - maxLines * 13f), 7f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }
    }
}
