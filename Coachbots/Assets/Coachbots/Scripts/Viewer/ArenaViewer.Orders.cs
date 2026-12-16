using System.Text;
using Coachbots.Api;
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

        private void OpenOrderLine(int side)
        {
            if (_match == null || _match.IsOver) return;
            _orderOpen = true;
            _orderSide = side;
            _orderText.Length = 0;
            Link.EnsureRunning(); // warm the helper up while the coach types
        }

        private void CloseOrderLine()
        {
            _orderOpen = false;
            _orderText.Length = 0;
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
            if (k.tabKey.wasPressedThisFrame) _orderSide = (_orderSide + 1) % _match.Robots.Count;
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) SendOrder(_orderSide, _orderText.ToString());
        }

        private void Flash(string text, float seconds = 2.5f) { _orderFlash = text; _orderFlashUntil = Time.unscaledTime + seconds; }

        private void SendOrder(int side, string words)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) { CloseOrderLine(); return; }
            if (_match == null || _match.IsOver) { CloseOrderLine(); return; }
            if (_orderPending[side] != null) { Flash($"{Name(side)} IS STILL TAKING ITS LAST ORDERS"); return; }
            float wait = _match.OrderCooldownLeft(side);
            if (wait > 0f) { Flash($"{Name(side)}: NEXT ORDER IN {wait:0.0} S"); return; }
            if (!Link.EnsureRunning()) { Flash((Link.Problem ?? "COACH HELPER NOT RUNNING").ToUpperInvariant(), 5f); return; }

            Robot r = _match.Robots[side];
            CoachOrders cur = r.Orders;
            // The situation the AI hears about: the nearest living enemy, plus how many robots and drones are around.
            Robot foe = null;
            foreach (Robot o in _match.Robots)
                if (o != r && o.Alive && o.Team != r.Team && (foe == null || Vec2.Distance(r.Position, o.Position) < Vec2.Distance(r.Position, foe.Position))) foe = o;
            int dronesUp = 0;
            foreach (Drone d in _match.Drones) if (d.Alive) dronesUp++;
            string foeText = foe == null ? "No enemy left standing." :
                $"Nearest enemy: {foe.Name} ({foe.Chassis} chassis), integrity {foe.Integrity * 100f:0}%, {Vec2.Distance(r.Position, foe.Position):0} units away.";
            string crowd = _match.Robots.Count > 2 ? $" {_match.Robots.Count} robots in the match ({(_match.Teams ? "2v2 teams" : "free-for-all")})." : "";
            string drones = dronesUp > 0 ? $" {dronesUp} hostile drones are flying (they shoot any robot within {_cfg.DroneRange:0} units)." : "";
            var req = new CoachHostRequest
            {
                op = "order",
                botName = $"{r.Name} ({r.Chassis} chassis)",
                note = words,
                summary = $"Match time {_match.Time:0.0} s of {_cfg.MaxMatchSeconds:0}. This robot: integrity {r.Integrity * 100f:0}%, energy {r.Energy:0}. " + foeText + crowd + drones,
                stance = StanceKey(cur.Stance), preferredRange = cur.PreferredRange, flank = FlankKey(cur.Flank), cover = CoverKey(cur.Cover),
                retreatBelow = cur.RetreatBelow, targetPart = PartKey(cur.TargetPart), pickups = PickupKey(cur.Pickups),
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
            var orders = new CoachOrders(ParseStance(reply.stance), reply.preferredRange, ParseFlank(reply.flank), ParseCover(reply.cover),
                reply.retreatBelow, ParsePart(reply.targetPart), ParsePickups(reply.pickups), words);
            if (!_match.GiveOrders(side, orders, out float wait))
            {
                Flash(_match.IsOver ? "MATCH OVER: ORDERS NOT GIVEN" : $"{Name(side)}: NEXT ORDER IN {wait:0.0} S");
                return;
            }
            _orderReply[side] = string.IsNullOrWhiteSpace(reply.text) ? "COPY." : reply.text.Trim();
            _orderReplyAt[side] = Time.unscaledTime;
            Popup card = _popups.Push(side, "orders", 3.2f, Now, 3);
            if (card != null)
            {
                card.Boxed = true;
                card.Accent = NeonPalette.Teams[side];
                card.Lines.Clear();
                card.Lines.Add(new PopupLine("\"" + _orderReply[side].ToUpperInvariant() + "\"", 10f, NeonPalette.Teams[side]));
                card.Lines.Add(new PopupLine($"ORDERS IN {reply.milliseconds / 1000f:0.0} S", 7.5f, NeonPalette.TextDim));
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
                _canvas.FillRect(min, max, NeonPalette.PanelFill);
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
                string hint = _voiceHeld ? "LET GO OF V TO SEND" : $"ENTER SEND  ·  TAB SWITCH ROBOT  ·  ESC CANCEL  ·  MATCH AT X{orderSlowMotion * playbackSpeed:0.##}";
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
                if (!_orderOpen) OpenOrderLine(_orderSide);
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

        // ------------------------------------------------------------ orders <-> strings

        private static string StanceKey(Stance s) => s == Stance.Aggressive ? "aggressive" : s == Stance.Balanced ? "balanced" : s == Stance.Cautious ? "cautious" : "bot_decides";
        private static string FlankKey(FlankSide f) => f == FlankSide.Left ? "left" : f == FlankSide.Right ? "right" : "bot_decides";
        private static string CoverKey(CoverUse c) => c == CoverUse.HugCover ? "hug_cover" : c == CoverUse.FightInOpen ? "fight_in_open" : "bot_decides";
        private static string PickupKey(PickupPolicy p) => p == PickupPolicy.Chase ? "chase" : p == PickupPolicy.Ignore ? "ignore" : "bot_decides";

        private static string PartKey(PartId? p)
        {
            if (p == null) return "none";
            switch (p.Value)
            {
                case PartId.RearHull: return "rear_hull";
                case PartId.FrontHull: return "front_hull";
                case PartId.TreadLeft: return "tread_left";
                case PartId.TreadRight: return "tread_right";
                case PartId.MainGun: return "main_gun";
                case PartId.MachineGun: return "machine_gun";
                case PartId.Radar: return "radar";
                default: return "none";
            }
        }

        private static Stance ParseStance(string s) => s == "aggressive" ? Stance.Aggressive : s == "balanced" ? Stance.Balanced : s == "cautious" ? Stance.Cautious : Stance.BotDecides;
        private static FlankSide ParseFlank(string s) => s == "left" ? FlankSide.Left : s == "right" ? FlankSide.Right : FlankSide.BotDecides;
        private static CoverUse ParseCover(string s) => s == "hug_cover" ? CoverUse.HugCover : s == "fight_in_open" ? CoverUse.FightInOpen : CoverUse.BotDecides;
        private static PickupPolicy ParsePickups(string s) => s == "chase" ? PickupPolicy.Chase : s == "ignore" ? PickupPolicy.Ignore : PickupPolicy.BotDecides;

        private static PartId? ParsePart(string s)
        {
            switch (s)
            {
                case "rear_hull": return PartId.RearHull;
                case "front_hull": return PartId.FrontHull;
                case "tread_left": return PartId.TreadLeft;
                case "tread_right": return PartId.TreadRight;
                case "main_gun": return PartId.MainGun;
                case "machine_gun": return PartId.MachineGun;
                case "radar": return PartId.Radar;
                default: return null;
            }
        }
    }
}
