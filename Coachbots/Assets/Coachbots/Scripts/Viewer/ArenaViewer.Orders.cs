using System.Text;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using UnityEngine.Windows.Speech;
#endif

namespace Coachbots.Viewer
{
    /// <summary>
    /// Live orders mid-match: T opens the order line (the match drops to slow motion while you type), or hold V
    /// and speak (Windows speech-to-text). The words go to the coach helper, which turns them into the robot's
    /// orders with a quick model call; the robot radios back an acknowledgement. One order per robot per
    /// cooldown (ArenaConfig.OrderCooldownSeconds).
    /// </summary>
    public sealed partial class ArenaViewer
    {
        [Header("Live orders")]
        [Tooltip("Match speed while the order line is open (1 = normal).")]
        [Range(0.05f, 1f)] public float orderSlowMotion = 0.25f;
        [Tooltip("Send a spoken order as soon as you let go of V. Off: it waits in the order line for Enter.")]
        public bool voiceAutoSend = true;

        private const int MaxOrderChars = 160;

        private bool _orderOpen;
        private int _orderSide;
        private readonly StringBuilder _orderText = new StringBuilder();
        private string _orderFlash;
        private float _orderFlashUntil;
        private readonly string[] _orderPending = new string[4];
        private readonly string[] _orderReply = new string[4];
        private readonly float[] _orderReplyAt = { -99f, -99f, -99f, -99f };
        private Match _orderMatch;

        private void ResetOrders()
        {
            _orderOpen = false;
            _orderText.Length = 0;
            for (int i = 0; i < 4; i++) { _orderPending[i] = null; _orderReply[i] = null; _orderReplyAt[i] = -99f; }
            if (_match != null && _orderSide >= _match.Robots.Count) _orderSide = 0;
            StopVoice(false);
        }

        /// <param name="slowMo">Online only: a typed order slows the match from your budget; a spoken one doesn't.</param>
        private void OpenOrderLine(int side, bool slowMo = true)
        {
            if (_match == null || _match.IsOver) return;
            if (Online)
            {
                if (_myRobot < 0) return;
                side = _myRobot; // online you order only your own robot
            }
            // Offline orders go through the coach helper (warmed up here while the coach types); without it, say so and stop.
            if (!Online && !Link.EnsureRunning()) { _keysQuietUntil = Time.unscaledTime + 1.5f; Flash((Link.Problem ?? "COACH HELPER NOT RUNNING").ToUpperInvariant(), 5f); return; }
            _orderOpen = true;
            _orderSide = side;
            _orderText.Length = 0;
            if (Online && slowMo) StartOnlineSlowMo();
        }

        private void CloseOrderLine()
        {
            _orderOpen = false;
            _orderText.Length = 0;
            StopOnlineSlowMo();
        }

        /// <summary>Typed characters while the order line is open. Returns true if it took the character.</summary>
        private bool OrderTextInput(char ch)
        {
            if (!_orderOpen) return false;
            if (_voiceHeld) return true; // the held V key auto-repeats; ignore it
            if (ch == '\b') { if (_orderText.Length > 0) _orderText.Length--; return true; }
            if (char.IsControl(ch) || _orderText.Length >= MaxOrderChars) return true;
            _orderText.Append(ch);
            return true;
        }

        /// <summary>Keys while the order line is open (instead of the normal match keys).</summary>
        private void UpdateOrderLine()
        {
            Keyboard k = Keyboard.current;
            if (k == null || _voiceHeld) return;
            if (k.escapeKey.wasPressedThisFrame) { CloseOrderLine(); return; }
            if (k.tabKey.wasPressedThisFrame && !Online) _orderSide = (_orderSide + 1) % _match.Robots.Count;
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) SendOrder(_orderSide, _orderText.ToString());
        }

        private void Flash(string text, float seconds = 2.5f) { _orderFlash = text; _orderFlashUntil = Time.unscaledTime + seconds; }

        private void SendOrder(int side, string words)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) { CloseOrderLine(); return; }
            if (_match == null || _match.IsOver) { CloseOrderLine(); return; }
            if (Online) { SendOnlineOrder(words); return; }
            if (_orderPending[side] != null) { Flash($"{Name(side)} IS STILL TAKING ITS LAST ORDERS"); return; }
            float wait = _match.OrderCooldownLeft(side);
            if (wait > 0f) { Flash($"{Name(side)}: NEXT ORDER IN {wait:0.0} S"); return; }
            if (!Link.EnsureRunning()) { Flash((Link.Problem ?? "COACH HELPER NOT RUNNING").ToUpperInvariant(), 5f); return; }

            Robot r = _match.Robots[side];
            CoachOrders cur = r.Orders;
            var req = new CoachHostRequest
            {
                op = "order",
                botName = OrderKeys.RobotLine(r),
                note = words,
                summary = OrderKeys.Situation(_match, side),
                stance = OrderKeys.Stance(cur.Stance), preferredRange = cur.PreferredRange, flank = OrderKeys.Flank(cur.Flank), cover = OrderKeys.Cover(cur.Cover),
                retreatBelow = cur.RetreatBelow, targetPart = OrderKeys.Part(cur.TargetPart), pickups = OrderKeys.Pickups(cur.Pickups),
                repairFirst = OrderKeys.RepairFirst(cur.RepairFirst), zone = OrderKeys.Zone(cur.Zone), energy = OrderKeys.Energy(r.EnergyMode),
            };
            Match sentFor = _match;
            _orderMatch = _match;
            _orderPending[side] = Link.Send(req, reply => OnOrderReply(side, words, sentFor, reply));
            CloseOrderLine();
        }

        private void OnOrderReply(int side, string words, Match sentFor, CoachHostReply reply)
        {
            if (_orderMatch != sentFor || _match != sentFor) return; // a new match started meanwhile
            _orderPending[side] = null;
            if (reply == null || !reply.ok)
            {
                Flash($"{Name(side)} ORDER FAILED: {(reply?.error ?? "no answer").ToUpperInvariant()}", 5f);
                return;
            }
            CoachOrders orders = OrderKeys.Make(reply.stance, reply.preferredRange, reply.flank, reply.cover, reply.retreatBelow, reply.targetPart, reply.pickups,
                reply.repairFirst, reply.zone, words);
            if (!_match.GiveOrders(side, orders, out float wait))
            {
                Flash(_match.IsOver ? "MATCH OVER: ORDERS NOT GIVEN" : $"{Name(side)}: NEXT ORDER IN {wait:0.0} S");
                return;
            }
            // A typed energy change ("go engine") is a press of that energy preset, on its own cooldown.
            EnergyMode? power = OrderKeys.ParseEnergy(reply.energy);
            if (power.HasValue && power.Value != _match.Robots[side].EnergyMode)
            {
                OrderButton b = power.Value == EnergyMode.Guns ? OrderButton.EnergyGuns : power.Value == EnergyMode.Engine ? OrderButton.EnergyEngine
                    : power.Value == EnergyMode.Armor ? OrderButton.EnergyArmor : OrderButton.EnergyEven;
                if (!_match.PressButton(side, b, out float energyWait))
                    Flash($"{Name(side)}: ENERGY CHANGE IN {energyWait:0.0} S");
            }
            ShowOrderAck(side, reply.text, reply.milliseconds / 1000f);
        }

        /// <summary>The robot radios back: a boxed card over it with its reply and how long the orders took.</summary>
        private void ShowOrderAck(int side, string text, float seconds)
        {
            if (side < 0 || side >= 4) return;
            _orderReply[side] = string.IsNullOrWhiteSpace(text) ? "COPY." : text.Trim();
            _orderReplyAt[side] = Time.unscaledTime;
            Popup card = _popups.Push(side, "orders", 3.2f, Now, 3);
            if (card != null)
            {
                card.Boxed = true;
                card.Accent = NeonPalette.Teams[side];
                card.Lines.Clear();
                card.Lines.Add(new PopupLine("\"" + _orderReply[side].ToUpperInvariant() + "\"", 10f, NeonPalette.Teams[side]));
                card.Lines.Add(new PopupLine($"ORDERS IN {seconds:0.0} S", 7.5f, NeonPalette.TextDim));
            }
        }

        // ------------------------------------------------------------ drawing

        /// <summary>Current orders under each corner panel, the order line, pending orders and flash messages.</summary>
        private void DrawOrders()
        {
            float w = _cfg.ArenaWidth;
            // With 3-4 robots the compact panels show each robot's orders themselves.
            for (int i = 0; i < (_match.Robots.Count == 2 ? 2 : 0); i++)
            {
                Robot r = _match.Robots[i];
                float x = i == 0 ? 12f : w - 12f;
                var align = i == 0 ? TextAlign.Left : TextAlign.Right;
                float y = _cfg.ArenaHeight - 244f;
                if (Online)
                {
                    if (OnlineOrdersLine(i, out string oh, out string ot))
                    {
                        _canvas.Text(oh, new Vector2(x, y), 7.5f, NeonPalette.TextDim, align, 0.1f);
                        if (ot != null) _canvas.Text(ot, new Vector2(x, y - 12f), 8.5f, NeonPalette.Teams[i], align, 0.5f);
                    }
                    continue;
                }
                if (!OrdersVisible(i)) continue;
                float cd = _match.OrderCooldownLeft(i);
                string head = _orderPending[i] != null ? "ORDERS: SENDING" + new string('.', 1 + (int)(Time.unscaledTime * 3f) % 3)
                    : cd > 0f ? $"ORDERS  ·  NEXT IN {cd:0.0}S" : "ORDERS";
                if (!r.Orders.IsEmpty || _orderPending[i] != null || cd > 0f)
                {
                    _canvas.Text(head, new Vector2(x, y), 7.5f, NeonPalette.TextDim, align, 0.1f);
                    if (!r.Orders.IsEmpty) _canvas.Text(r.Orders.ToString(), new Vector2(x, y - 12f), 8.5f, NeonPalette.Teams[i], align, 0.5f);
                }
            }

            if (_orderOpen || _voiceHeld || _voiceFinishing)
            {
                Color team = NeonPalette.Teams[_orderSide];
                Vector2 min = new Vector2(w * 0.5f - 460f, 34f), max = new Vector2(w * 0.5f + 460f, 76f);
                // Solid, so what's written behind it (the ghost lines, the feed) doesn't show through.
                _canvas.Backdrop(min + Vector2.one, max - Vector2.one, NeonPalette.WithAlpha(NeonPalette.PanelFill, 1f));
                _canvas.Rect(min, max, 1.5f, team, 0.8f);
                string who = $"ORDERS FOR {Name(_orderSide)}";
                _canvas.Text(who, new Vector2(min.x + 12f, max.y - 13f), 9f, team, TextAlign.Left, 0.5f);
                string body;
                if (_voiceHeld || _voiceFinishing)
                {
                    string heard = (_orderText.ToString() + " " + (_voicePartial ?? "")).Trim();
                    body = (_voiceHeld ? "LISTENING... " : "HEARD: ") + heard.ToUpperInvariant();
                }
                else body = _orderText.ToString().ToUpperInvariant() + ((int)(Time.unscaledTime * 2f) % 2 == 0 ? "_" : " ");
                _canvas.Text(body, new Vector2(min.x + 12f, min.y + 12f), 10f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                string hint = Online ? OnlineOrderHint() : _voiceHeld ? "LET GO OF V TO SEND" : $"ENTER SEND  ·  TAB SWITCH ROBOT  ·  ESC CANCEL  ·  MATCH AT X{orderSlowMotion * playbackSpeed:0.##}";
                _canvas.Text(hint, new Vector2(max.x - 12f, max.y - 13f), 7.5f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            }

            if (_orderFlash != null && Time.unscaledTime < _orderFlashUntil)
                _canvas.Text(_orderFlash, new Vector2(w * 0.5f, 88f), 9f, NeonPalette.Amber, TextAlign.Center, 0.5f);
        }

        // ------------------------------------------------------------ voice (hold V)

        private bool _voiceHeld, _voiceFinishing;
        private string _voicePartial;
        private float _voiceFinishBy;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private DictationRecognizer _dictation;
#endif

        /// <summary>Hold V to talk to a robot. Runs every match frame, before the order line's keys.</summary>
        private void UpdateVoice()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (!_voiceHeld && !_voiceFinishing && k.vKey.wasPressedThisFrame && (!_orderOpen || _orderText.Length == 0))
            {
                if (!_orderOpen) OpenOrderLine(_orderSide, false);
                if (_orderOpen) StartVoice();
            }
            else if (_voiceHeld && !k.vKey.isPressed)
            {
                _voiceHeld = false;
                _voiceFinishing = true;
                _voiceFinishBy = Time.unscaledTime + 2.5f;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (_dictation != null && _dictation.Status == SpeechSystemStatus.Running) _dictation.Stop();
                else FinishVoice();
#else
                FinishVoice();
#endif
            }
            if (_voiceFinishing && Time.unscaledTime > _voiceFinishBy) FinishVoice();
        }

        /// <summary>Set once Windows refuses dictation, so V stops retrying the microphone for this session.</summary>
        private bool _voiceUnavailable;

        private void VoiceOffMessage() =>
            Flash("VOICE IS OFF IN WINDOWS: SETTINGS > PRIVACY & SECURITY > SPEECH > TURN ON ONLINE SPEECH RECOGNITION.  T TO TYPE INSTEAD", 7f);

        private void StartVoice()
        {
            if (_voiceUnavailable) { VoiceOffMessage(); CloseOrderLine(); return; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try
            {
                if (_dictation == null)
                {
                    _dictation = new DictationRecognizer(ConfidenceLevel.Low, DictationTopicConstraint.Dictation);
                    _dictation.DictationHypothesis += text => _voicePartial = text;
                    _dictation.DictationResult += (text, confidence) =>
                    {
                        if (_orderText.Length > 0) _orderText.Append(' ');
                        _orderText.Append(text);
                        _voicePartial = null;
                    };
                    _dictation.DictationComplete += cause => { if (_voiceFinishing) FinishVoice(); };
                    _dictation.DictationError += (error, hresult) =>
                    {
                        _voiceUnavailable = true;
                        VoiceOffMessage();
                        StopVoice(false);
                    };
                }
                _voicePartial = null;
                _orderText.Length = 0;
                if (_dictation.Status != SpeechSystemStatus.Running) _dictation.Start();
                _voiceHeld = true;
            }
            catch (System.Exception e)
            {
                Flash("VOICE UNAVAILABLE: " + e.Message.ToUpperInvariant(), 6f);
                _voiceHeld = false;
            }
#else
            Flash("VOICE NEEDS WINDOWS SPEECH RECOGNITION", 4f);
#endif
        }

        /// <summary>Speech is in: send it (or leave it in the order line to edit).</summary>
        private void FinishVoice()
        {
            if (!_voiceFinishing) return;
            _voiceFinishing = false;
            if (!string.IsNullOrEmpty(_voicePartial) && _orderText.Length == 0) _orderText.Append(_voicePartial);
            _voicePartial = null;
            if (_orderText.Length == 0) { Flash("DIDN'T CATCH THAT"); CloseOrderLine(); return; }
            if (voiceAutoSend) SendOrder(_orderSide, _orderText.ToString());
        }

        private void StopVoice(bool keepLine)
        {
            _voiceHeld = false;
            _voiceFinishing = false;
            _voicePartial = null;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try { if (_dictation != null && _dictation.Status == SpeechSystemStatus.Running) _dictation.Stop(); } catch (System.Exception) { }
#endif
            if (!keepLine) _orderOpen = false;
        }

        private void OnDestroy()
        {
            StopOnline();
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (_dictation != null) { try { _dictation.Dispose(); } catch (System.Exception) { } _dictation = null; }
#endif
        }
    }
}
