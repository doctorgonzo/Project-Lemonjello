using System.Collections.Generic;
using Coachbots.Punch;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch!'s HUD and screens (phase 3): both fighters' health and gas with a face-and-torso damage diagram, the round
    /// clock, the orders card with its cooldown ring, and the intro, between-rounds and result screens. The numbers come
    /// from <see cref="PunchReport"/> (checked in SimRunner); this file only lays them out.
    /// Canvas units: 1080 tall, (0, 0) at the centre, text positioned by its baseline.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const float BarW = 320f;
        private string _heard = "";

        private float HalfW => 540f * _cam.aspect;

        private void DrawHud()
        {
            if (_introLeft > 0f) { DrawIntro(); Button(Box(0f, -440f, 160f, 36f), "SKIP", NeonPalette.Bright, SkipIntro); DrawToolbar(); return; }
            DrawTop();
            // The finish is watched before it's read: the result comes up a few seconds later, or at a click.
            if (_match.IsOver && !ResultUp)
            {
                HitArea(Rect.MinMaxRect(-HalfW, -540f, HalfW, 540f), () => _resultAt = 0f);
                Color won = _match.Result == null || _match.Result.Winner < 0 ? NeonPalette.Bright : NeonPalette.Teams[_match.Result.Winner];
                _canvas.Text(PunchReport.Headline(_match), new Vector2(0f, 330f), 34f, won, TextAlign.Center, 1.1f);
                return;
            }
            if (Betting)
            {
                DrawCentreMessages();
                if (_match.IsOver) DrawResult();
                DrawRivalBark();
                if (!_match.IsOver || !_showReport) DrawSpectatorHud();
                DrawHelp();
                if (!_match.IsOver) DrawBellButton();
                DrawToolbar();
                return;
            }
            DrawOrdersCard();
            DrawCentreMessages();
            DrawVoice();
            if (_match.IsOver) DrawResult();
            else if (InBreak) DrawCorner();
            DrawRivalBark();
            DrawHelp();
            if (!_match.IsOver) { DrawTalkButton(); DrawBellButton(); }
            if (!_match.IsOver || Online) DrawToolbar();
        }

        // ============================================================ top: fighters and clock

        private void DrawTop()
        {
            PunchConfig cfg = _match.Config;
            float halfW = HalfW;
            FighterBlock(_match.Fighters[0], new Vector2(-halfW + 40f, 498f), NeonPalette.Teams[0], true);
            FighterBlock(_match.Fighters[1], new Vector2(halfW - 40f, 498f), NeonPalette.Teams[1], false);

            int left = Mathf.Max(0, cfg.RoundTicks - _match.RoundTick) / cfg.TickRate;
            bool fighting = _match.Phase == PunchPhase.Fighting;
            string clock = PreFight ? "READY" : fighting ? $"{left / 60}:{left % 60:00}" : _match.IsOver ? "FINAL" : "BREAK";
            Color clockColour = fighting && left <= 10 ? NeonPalette.Red : NeonPalette.Bright;
            _canvas.Text($"ROUND {_match.Round} OF {_match.RoundsTotal}" + (_match.Title ? "  ·  TITLE" : ""), new Vector2(0f, 506f), 11f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            _canvas.Text(clock, new Vector2(0f, 462f), 34f, clockColour, TextAlign.Center, 0.7f);
            // One line under the clock: the judges' running totals once a round has been scored, and who's reffing.
            string under = "";
            if (_match.RoundScores.Count > 0)
            {
                int p0 = 0, p1 = 0;
                foreach (int[] c in _match.RoundScores) { p0 += c[0]; p1 += c[1]; }
                under = $"CARDS {p0}-{p1}";
            }
            if (_match.Ref != null && fighting) under += (under.Length > 0 ? "  ·  " : "") + $"REF {_match.Ref.Name}, {PunchReferee.Describe(_match.Ref.Kind).Split(':')[0]}";
            _canvas.Text(under, new Vector2(0f, 436f), 11f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        /// <summary>Name, health, gas, knockdowns and the damage diagram, anchored at a top corner.</summary>
        private void FighterBlock(PunchFighter f, Vector2 at, Color team, bool leftSide)
        {
            PunchConfig cfg = _match.Config;
            TextAlign align = leftSide ? TextAlign.Left : TextAlign.Right;
            float dir = leftSide ? 1f : -1f;
            _canvas.Text(f.Name, at, 16f, team, align, 0.6f);
            if (f.Stats.Knockdowns > 0)
            {
                // A dot per time down.
                float nameW = SdfFont.Measure(f.Name, 16f);
                for (int i = 0; i < f.Stats.Knockdowns; i++)
                    _canvas.FillCircle(at + new Vector2(dir * (nameW + 16f + i * 14f), 7f), 4.5f, NeonPalette.Red, 10);
            }

            float hp = Mathf.Clamp01(f.Health / cfg.MaxHealth), gas = Mathf.Clamp01(f.Stamina / cfg.MaxStamina);
            Bar(at + new Vector2(0f, -30f), dir, 14f, hp, hp < 0.3f ? NeonPalette.Red : team, "HEALTH");
            Bar(at + new Vector2(0f, -54f), dir, 9f, gas, gas < 0.25f ? NeonPalette.Amber : NeonPalette.Energy, "GAS");

            Diagram(f, at + new Vector2(dir * (BarW + 116f), -26f), team);
            if (f.Stunned && !f.Down)
            {
                // Loud on purpose (designer 2026-12-18: "something very obvious"): big, and beating.
                float beat = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f);
                _canvas.Text("STUNNED", at + new Vector2(0f, -90f), 24f + 3f * beat, beat > 0.5f ? NeonPalette.Amber : NeonPalette.Red, align, 1f);
            }
            // Phase 10: the ref's book on him, and a cut.
            string book = "";
            if (f.Stats.Warnings > 0) book += $"WARNED x{f.Stats.Warnings}";
            if (f.Stats.PointsDeducted > 0) book += (book.Length > 0 ? "  ·  " : "") + $"-{f.Stats.PointsDeducted} PT" + (f.Stats.PointsDeducted >= _match.DqPoints - 1 ? " · ONE FROM DQ" : "");
            float cut = Mathf.Max(f.Cut[0], f.Cut[1]);
            if (cut > 0.15f) book += (book.Length > 0 ? "  ·  " : "") + (cut > 0.6f ? "BAD CUT" : "CUT");
            if (book.Length > 0) _canvas.Text(book, at + new Vector2(0f, f.Stunned && !f.Down ? -114f : -78f), 11f, f.Stats.PointsDeducted > 0 ? NeonPalette.Red : NeonPalette.Amber, align, 0.3f);

        }

        private void Bar(Vector2 from, float dir, float h, float frac, Color c, string label)
        {
            Vector2 a = from, b = from + new Vector2(dir * BarW, h);
            _canvas.FillRect(Vector2.Min(a, b), Vector2.Max(a, b), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.8f));
            _canvas.Rect(Vector2.Min(a, b), Vector2.Max(a, b), 1.2f, NeonPalette.Scale(c, 0.45f), 0.2f);
            float filled = BarW * frac;
            if (filled > 1f)
            {
                Vector2 fb = from + new Vector2(dir * filled, h);
                _canvas.FillRect(Vector2.Min(from, fb), Vector2.Max(from, fb), NeonPalette.WithAlpha(c, 0.85f));
            }
            _canvas.Text(label, from + new Vector2(dir * (BarW + 8f), h * 0.5f - 3.5f), 7f, NeonPalette.TextDim, dir > 0f ? TextAlign.Left : TextAlign.Right, 0f);
        }

        /// <summary>
        /// A small face and torso facing the viewer (so the fighter's left side is on the screen's right), each eye,
        /// cheek and rib panel lit by how hurt it is.
        /// </summary>
        private void Diagram(PunchFighter f, Vector2 at, Color team)
        {
            _canvas.PushTransform(at, 0f, 1.25f);
            DiagramAt(f, Vector2.zero, team);
            _canvas.PopTransform();
        }

        private void DiagramAt(PunchFighter f, Vector2 c, Color team)
        {
            Color line = NeonPalette.Scale(team, 0.55f);
            Vector2 head = c + new Vector2(0f, 14f);
            var pts = new List<Vector2>(8);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * Mathf.PI / 4f;
                pts.Add(head + new Vector2(Mathf.Cos(a) * 16f, Mathf.Sin(a) * 19f));
            }
            _canvas.Polyline(pts, true, 1.3f, line, 0.2f);
            for (int side = 0; side < 2; side++)
            {
                // Fighter's left (side 0) on the screen's right.
                float x = side == 0 ? 1f : -1f;
                Color eye = Hurt(f.Eye[side], team), cheek = Hurt(f.Cheek[side], team), ribs = Hurt(f.Ribs[side], team);
                float shut = Mathf.Lerp(3f, 0.6f, f.Eye[side]);
                _canvas.FillRect(head + new Vector2(x * 7f - 4f, 3f - shut * 0.5f), head + new Vector2(x * 7f + 4f, 3f + shut * 0.5f), eye);
                _canvas.FillPolygon(new[] { head + new Vector2(x * 4f, -3f), head + new Vector2(x * 12f, -2f), head + new Vector2(x * 10f, -9f), head + new Vector2(x * 4f, -9f) }, cheek);
                _canvas.FillRect(c + new Vector2(x > 0f ? 2f : -15f, -36f), c + new Vector2(x > 0f ? 15f : -2f, -16f), ribs);
            }
            _canvas.Rect(c + new Vector2(-17f, -40f), c + new Vector2(17f, -6f), 1.3f, line, 0.2f);
        }

        /// <summary>Unhurt: a faint team tint; then amber; red at the worst.</summary>
        private static Color Hurt(float v, Color team)
        {
            if (v < 0.04f) return NeonPalette.WithAlpha(NeonPalette.Scale(team, 0.3f), 0.6f);
            return v < 0.5f ? Color.Lerp(NeonPalette.Scale(NeonPalette.Amber, 0.6f), NeonPalette.Amber, v * 2f)
                            : Color.Lerp(NeonPalette.Amber, NeonPalette.Red, (v - 0.5f) * 2f);
        }

        // ============================================================ bottom: the orders card

        private void DrawOrdersCard()
        {
            PunchFighter me = _match.Fighters[_me];
            List<(string text, bool able)> chips = PunchReport.CardChips(_match, _me);
            const float y = -410f;
            float h = 12f, padX = 12f, gap = 8f, total = 0f;
            foreach (var c in chips) total += SdfFont.Measure(c.text, h) + padX * 2f + gap;
            total -= gap;
            float room = HalfW * 2f - 160f;
            if (total > room) { float k = room / total; padX *= k; gap *= k; h = Mathf.Max(SdfFont.MinHeight, h * k); total = -gap; foreach (var c in chips) total += SdfFont.Measure(c.text, h) + padX * 2f + gap; }
            float x = -total * 0.5f + 26f;
            Color edge = Color.Lerp(NeonPalette.Scale(NeonPalette.Teams[_me], 0.55f), NeonPalette.Amber, _cardFlash);
            _canvas.Text(Coaching ? "YOUR ORDERS" : me.Name + "'S ORDERS", new Vector2(x, y + 30f), 11f, NeonPalette.TextDim, TextAlign.Left, 0f);
            foreach ((string c, bool able) in chips)
            {
                float w = SdfFont.Measure(c, h) + padX * 2f;
                Vector2 min = new Vector2(x, y - 9f), max = new Vector2(x + w, y + h + 9f);
                _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.85f));
                _canvas.Rect(min, max, 1.5f + _cardFlash, able ? edge : NeonPalette.WithAlpha(NeonPalette.TextDim, 0.5f), 0.3f + _cardFlash);
                _canvas.Text(c, new Vector2(x + padX, y), h, able ? Color.Lerp(NeonPalette.Bright, NeonPalette.Amber, _cardFlash * 0.6f) : NeonPalette.TextDim, TextAlign.Left, able ? 0.3f : 0f);
                // Told to, but his body won't do it right now: struck out.
                if (!able) _canvas.FillRect(new Vector2(x + padX * 0.6f, y + h * 0.5f - 1f), new Vector2(x + w - padX * 0.6f, y + h * 0.5f + 1f), NeonPalette.WithAlpha(NeonPalette.Red, 0.9f));
                x += w + gap;
            }

            // The cooldown ring, left of the card: empty while the corner can't be heard, a full ring when it can.
            float cd = PunchReport.CooldownLeft(_match, _me);
            Vector2 ring = new Vector2(-total * 0.5f - 8f, y + h * 0.5f);
            float frac = 1f - cd / _match.Config.OrderCooldownSeconds;
            _canvas.Circle(ring, 17f, 1.2f, NeonPalette.Scale(NeonPalette.Teams[_me], 0.35f), 0.1f, 28);
            if (cd <= 0f) _canvas.Circle(ring, 17f, 2.6f, NeonPalette.Energy, 0.6f, 28);
            else _canvas.Arc(ring, 17f, 90f, 90f - 360f * frac, 2.6f, NeonPalette.Amber, 0.5f, 28);
            _canvas.Text(cd <= 0f ? "GO" : cd.ToString("0.0"), ring + new Vector2(0f, -5f), 11f, cd <= 0f ? NeonPalette.Energy : NeonPalette.Amber, TextAlign.Center, 0.2f);

            // Heard but not yet in effect (the half-second before the fighter changes).
            if (me.PendingOrders != null)
                _canvas.Text("HEARD: " + _heard, new Vector2(0f, y + 48f), 12f, NeonPalette.Amber, TextAlign.Center, 0.4f);
        }

        // ============================================================ centre messages

        // ------------------------------------------------------------ the ref's calls (phase 10)

        private string _refCall;
        private float _refCallUntil;
        private Color _refCallColour;

        private static string FoulName(float v) => (FoulKind)(int)v switch
        {
            FoulKind.LowBlow => "LOW BLOW",
            FoulKind.Headbutt => "HEADBUTT",
            FoulKind.Rabbit => "RABBIT PUNCH",
            FoulKind.HoldHit => "HOLDING AND HITTING",
            FoulKind.Late => "LATE SHOT",
            FoulKind.Holding => "HOLDING",
            _ => "FOUL",
        };

        /// <summary>A big call in the middle of the screen for what the ref does; the crowd reacts to fouls.</summary>
        private void RefCall(PunchEvent e)
        {
            string who = e.Fighter == 0 || e.Fighter == 1 ? _match.Fighters[e.Fighter].Name.ToUpperInvariant() : "";
            void Call(string text, Color c, float secs = 2f) { _refCall = text; _refCallColour = c; _refCallUntil = Time.unscaledTime + secs; }
            switch (e.Type)
            {
                case PunchEventType.Foul: _excitement = Mathf.Max(_excitement, 0.6f); break;
                case PunchEventType.RefBreak: Call("BREAK!", NeonPalette.Bright, 1f); break;
                case PunchEventType.RefTime: Call("TIME!", NeonPalette.Bright, 1.4f); break;
                case PunchEventType.Warning: Call($"WARNING · {FoulName(e.Value)} · {who}", NeonPalette.Amber); break;
                case PunchEventType.PointDeducted: Call($"POINT DEDUCTED · {FoulName(e.Value)} · {who}", NeonPalette.Red, 2.6f); break;
                case PunchEventType.Disqualified: Call($"{who} DISQUALIFIED", NeonPalette.Red, 4f); break;
                case PunchEventType.CornerWarned: Call($"REF WARNS {who}'S CORNER", NeonPalette.Amber); break;
                case PunchEventType.RefWatching: Call($"REF WATCHING {who}", NeonPalette.TextDim, 1.6f); break;
                case PunchEventType.HeadClash: Call("CLASH OF HEADS", NeonPalette.Amber, 1.6f); break;
                case PunchEventType.Cut: Call($"{who} IS CUT", NeonPalette.Red, 1.6f); break;
                case PunchEventType.DoctorCheck: Call(e.Value > 0.5f ? "THE DOCTOR STOPS IT" : "THE DOCTOR LOOKS · FIGHT ON", e.Value > 0.5f ? NeonPalette.Red : NeonPalette.Amber, 2.4f); break;
                case PunchEventType.RefStoppage: Call("THE REFEREE STOPS IT", NeonPalette.Red, 3f); break;
            }
        }

        /// <summary>We're in somebody's corner (false for a watcher: nobody on screen is "you").</summary>
        private bool Coaching => !_spectating && !(Online && _watching);

        /// <summary>
        /// One line of news under the clock, the most important thing there is to say: paused, then our own last word,
        /// who's down, the ref's call, his time out, and the commentary when it's quiet. They used to have a spot each, a
        /// dozen units apart, and pile up. On the stool it sits under the bell button instead.
        /// </summary>
        private void DrawNews()
        {
            Vector2 at = new Vector2(0f, InBreak && !Betting ? 284f : 388f);
            float now = Time.unscaledTime;
            PunchFighter down = _match.Fighters[0].Down ? _match.Fighters[0] : _match.Fighters[1].Down ? _match.Fighters[1] : null;
            void Say(string text, float size, Color c, float left = 9f)
            {
                float a = Mathf.Clamp01(left / 0.4f);
                _canvas.Text(text, at, size, NeonPalette.WithAlpha(c, a), TextAlign.Center, size > 16f ? 0.8f : 0.4f);
            }
            if (_paused) Say("PAUSED", 22f, NeonPalette.Bright);
            else if (now < _noteUntil) Say(_note, 14f, NeonPalette.Amber);
            else if (down != null && !_match.IsOver) Say(!Coaching ? down.Name + " IS DOWN!" : down.Index == _me ? "YOU'RE DOWN!" : "HE'S DOWN!", 20f, NeonPalette.Red);
            else if (now < _refCallUntil && !string.IsNullOrEmpty(_refCall)) Say(_refCall, 20f, _refCallColour, _refCallUntil - now);
            else if (_match.Ref != null && _match.Ref.TimeTicks > 0 && !_match.IsOver) Say("TIME OUT", 16f, NeonPalette.Amber);
            else if (_commentary?.Line != null && !InBreak && now < _commentaryUntil) Say(_commentary.Line, 13f, NeonPalette.Amber, _commentaryUntil - now);
        }

        private void DrawCentreMessages()
        {
            DrawNews();
            if (_roundBanner > 0f && _match.Phase == PunchPhase.Fighting)
            {
                float a = Mathf.Clamp01(_roundBanner / 0.5f);
                _canvas.Text($"ROUND {_match.Round}", new Vector2(0f, 250f), 48f, NeonPalette.WithAlpha(NeonPalette.Bright, a), TextAlign.Center, 1f);
                if (_match.Round == _match.RoundsTotal) _canvas.Text("FINAL ROUND", new Vector2(0f, 212f), 14f, NeonPalette.WithAlpha(NeonPalette.Amber, a), TextAlign.Center, 0.5f);
            }
            int count = Mathf.Max(_match.Fighters[0].Down ? _match.Fighters[0].Count : 0, _match.Fighters[1].Down ? _match.Fighters[1].Count : 0);
            if (count > 0 && !_match.IsOver)
            {
                // On a dark plate, so whatever's behind it (the crowd's signs) can't be read into it.
                _canvas.FillRect(new Vector2(-75f, 252f), new Vector2(75f, 368f), NeonPalette.WithAlpha(NeonPalette.Background.linear, 0.8f));
                _canvas.Text(count.ToString(), new Vector2(0f, 270f), 80f, NeonPalette.Red, TextAlign.Center, 1.2f);
            }
        }

        private void DrawHelp()
        {
            if (_match.IsOver) return;
            if (Coaching && _voiceUnavailable && !LocalEar.Use)
            {
                _canvas.Text(_voiceOffInWindows ? "YOUR CORNER CAN'T BE HEARD: WINDOWS' SPEECH RECOGNITION IS OFF. CLICK TURN ON VOICE, SWITCH ON \"ONLINE SPEECH RECOGNITION\", AND COME BACK."
                    : "WINDOWS COULDN'T START LISTENING. CHECK A MICROPHONE IS PLUGGED IN, THEN TRY AGAIN.", new Vector2(0f, -462f), 11f, NeonPalette.Red, TextAlign.Center, 0.2f);
                return;
            }
            string text = _spectating ? (InBreak || PreFight ? "CLICK A PRICE TO BET  ·  PICK YOUR STAKE FIRST" : "THE BOOKIE ASKS ONE A ROUND: CLICK AN ANSWER OR PRESS 1-3")
                : Online && _watching ? "WATCHING  ·  YOU HEAR BOTH CORNERS"
                : (InBreak ? "HOLD THE TALK BUTTON (OR V) AND TALK TO YOUR FIGHTER" : "HOLD THE SHOUT BUTTON (OR V) AND SHOUT TO YOUR FIGHTER") + (_aiReady || Online ? "" : "  ·  OFFLINE: SIMPLE ORDERS ONLY");
            _canvas.Text(text, new Vector2(0f, -462f), 11f, NeonPalette.Text, TextAlign.Center, 0.2f);
        }

        // ============================================================ screens

        private void Shade(float alpha) =>
            _canvas.FillRect(new Vector2(-HalfW - 10f, -560f), new Vector2(HalfW + 10f, 560f), NeonPalette.WithAlpha(NeonPalette.Background.linear, alpha));

        private void DrawIntro()
        {
            float t = IntroSeconds - _introLeft;
            Shade(0.72f);
            _canvas.Text("PUNCH!", new Vector2(0f, 250f), 72f, NeonPalette.Amber, TextAlign.Center, 1.4f);
            _canvas.Text(_match.Title ? "TITLE FIGHT  ·  5 ROUNDS" : $"{_match.RoundsTotal} ROUNDS", new Vector2(0f, 200f), 14f, NeonPalette.Text, TextAlign.Center, 0.3f);
            float slide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.7f));
            _canvas.Text(_match.Fighters[0].Name, new Vector2(Mathf.Lerp(-900f, -60f, slide), 60f), 44f, NeonPalette.Teams[0], TextAlign.Right, 1f);
            _canvas.Text("VS", new Vector2(0f, 64f), 18f, NeonPalette.TextDim, TextAlign.Center, 0.3f);
            _canvas.Text(_match.Fighters[1].Name, new Vector2(Mathf.Lerp(900f, 60f, slide), 60f), 44f, NeonPalette.Teams[1], TextAlign.Left, 1f);
            string Side(int f) => !Coaching ? (f == 0 ? "RED CORNER" : "BLUE CORNER") : f == _me ? "YOUR CORNER" : _opponent.Nickname.Length > 0 ? $"\"{_opponent.Nickname}\"" : "THEIR CORNER";
            _canvas.Text(Side(0), new Vector2(-60f, 30f), 11f, NeonPalette.TextDim, TextAlign.Right, 0f);
            _canvas.Text(Side(1), new Vector2(60f, 30f), 11f, NeonPalette.TextDim, TextAlign.Left, 0f);
            if (_paused) _canvas.Text("PAUSED", new Vector2(0f, -220f), 22f, NeonPalette.Amber, TextAlign.Center, 0.8f);
            if (_career) _canvas.Text($"CAREER  ·  FIGHT {PunchOpponents.Ladder().FindIndex(s => s.Id == _opponent.Id) + 1} OF {PunchOpponents.Ladder().Count}", new Vector2(0f, 160f), 11f, NeonPalette.Amber, TextAlign.Center, 0.3f);
            if (_match.Ref != null)
                _canvas.Text($"REFEREE  {_match.Ref.Name}  ·  {PunchReferee.Describe(_match.Ref.Kind).Split(':')[0]}", new Vector2(0f, -10f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            if (_introLeft < 1.4f)
            {
                float a = Mathf.Clamp01((1.4f - _introLeft) / 0.3f);
                _canvas.Text("ROUND 1", new Vector2(0f, -90f), 40f, NeonPalette.WithAlpha(NeonPalette.Bright, a), TextAlign.Center, 1f);
                _canvas.Text("FIGHT!", new Vector2(0f, -140f), 22f, NeonPalette.WithAlpha(NeonPalette.Red, a), TextAlign.Center, 0.9f);
            }
        }

        private void DrawResult()
        {
            PunchResult r = _match.Result;
            Shade(0.55f);
            if (_showReport) { DrawCoachingReport(); return; }
            Panel(new Vector2(-500f, -200f), new Vector2(500f, 330f));
            Color wc = r.Winner < 0 ? NeonPalette.Bright : NeonPalette.Teams[r.Winner];
            _canvas.Text(PunchReport.Headline(_match), new Vector2(0f, 270f), 34f, wc, TextAlign.Center, 1.1f);
            _canvas.Text(PunchReport.HeadlineDetail(_match), new Vector2(0f, 236f), 13f, NeonPalette.Text, TextAlign.Center, 0.3f);

            // Scorecards: a column per round scored.
            int n = _match.RoundScores.Count;
            if (n > 0)
            {
                float colW = 64f, x0 = -(n + 1) * colW * 0.5f + colW * 0.5f + 60f;
                float y = 196f;
                for (int i = 0; i <= n; i++)
                    _canvas.Text(i < n ? $"R{i + 1}" : "TOTAL", new Vector2(x0 + i * colW, y), 9f, NeonPalette.TextDim, TextAlign.Center, 0f);
                for (int f = 0; f < 2; f++)
                {
                    float fy = y - 24f - f * 22f;
                    _canvas.Text(_match.Fighters[f].Name, new Vector2(x0 - colW * 0.7f, fy), 11f, NeonPalette.Teams[f], TextAlign.Right, 0.2f);
                    for (int i = 0; i < n; i++)
                        _canvas.Text(_match.RoundScores[i][f].ToString(), new Vector2(x0 + i * colW, fy), 11f, NeonPalette.Bright, TextAlign.Center, 0.1f);
                    _canvas.Text(r.Points[f].ToString(), new Vector2(x0 + n * colW, fy), 11f, NeonPalette.Amber, TextAlign.Center, 0.2f);
                }
            }
            FighterLine[] all = PunchReport.Lines(_match.Events);
            Columns(all, n > 0 ? 100f : 180f);
            Wrapped(_spectating ? BookResultLine() : CareerLine(), new Vector2(0f, -160f), 11f, 940f, 17f, _spectating ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Center);
            DrawResultButtons(-240f);
        }

        private bool _showReport;
        private List<CoachingRow> _reportRows;

        /// <summary>Every plan you gave, when, and what came of it: green worked, red hurt you.</summary>
        private void DrawCoachingReport()
        {
            _reportRows ??= PunchCoaching.Build(_match, _me);
            const int MaxRows = 14;
            int shown = Mathf.Min(MaxRows, _reportRows.Count);
            float rowH = 34f, top = 300f;
            Vector2 min = new Vector2(-720f, top - 90f - shown * rowH), max = new Vector2(720f, top + 40f);
            Panel(min, max);
            _canvas.Text("COACHING REPORT", new Vector2(0f, top), 22f, NeonPalette.Amber, TextAlign.Center, 0.8f);
            _canvas.Text("EVERY PLAN YOU GAVE, AND WHAT CAME OF IT", new Vector2(0f, top - 28f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            float y = top - 70f;
            // The last rows if there are too many (the end of the fight matters most).
            for (int i = _reportRows.Count - shown; i < _reportRows.Count; i++)
            {
                CoachingRow r = _reportRows[i];
                Color verdict = r.Verdict > 0 ? NeonPalette.Teams[_me] : r.Verdict < 0 ? NeonPalette.Red : NeonPalette.TextDim;
                _canvas.Text(PunchCoaching.When(_match, r), new Vector2(min.x + 28f, y), 11f, NeonPalette.TextDim, TextAlign.Left, 0f);
                _canvas.Text(PunchReport.OrdersCard(r.Orders), new Vector2(min.x + 120f, y), 11f, NeonPalette.Bright, TextAlign.Left, 0.1f);
                _canvas.Text(r.Note, new Vector2(min.x + 120f, y - 15f), 9f, verdict, TextAlign.Left, 0.1f);
                _canvas.Text(r.Verdict > 0 ? "WORKED" : r.Verdict < 0 ? "HURT YOU" : "EVEN", new Vector2(max.x - 28f, y), 11f, verdict, TextAlign.Right, 0.3f);
                y -= rowH;
            }
            if (_reportRows.Count > shown) _canvas.Text($"(AND {_reportRows.Count - shown} EARLIER)", new Vector2(0f, y + 8f), 9f, NeonPalette.TextDim, TextAlign.Center, 0f);
            DrawResultButtons(min.y - 34f);
        }

        private void Panel(Vector2 min, Vector2 max)
        {
            _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill.linear, 1f));
            _canvas.Rect(min, max, 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 0.8f);
        }

        /// <summary>Two columns of stats (one per fighter) with the injuries under each, starting at y.</summary>
        private void Columns(FighterLine[] lines, float y)
        {
            for (int f = 0; f < 2; f++)
            {
                FighterLine l = lines[f];
                float x = f == 0 ? -230f : 230f;
                Color team = NeonPalette.Teams[f];
                _canvas.Text(_match.Fighters[f].Name, new Vector2(x, y), 16f, team, TextAlign.Center, 0.5f);
                var rows = new List<(string k, string v)>
                {
                    ("LANDED", $"{l.Landed} / {l.Thrown}  ({l.Accuracy:P0})"),
                    ("HEAD · BODY", $"{l.HeadLanded} · {l.BodyLanded}"),
                    ("DAMAGE", l.Damage.ToString("0")),
                    ("COUNTERS", l.Counters.ToString()),
                    ("BLOCKED · SLIPPED", $"{l.Blocked} · {l.Evaded}"),
                    ("PARRIED · WEAVED", $"{l.Parried} · {l.Weaved}"),
                    ("HAYMAKERS", $"{l.HaymakersLanded} / {l.Haymakers}"),
                };
                if (l.StunsScored > 0) rows.Add(("STUNNED HIM", l.StunsScored.ToString()));
                if (l.KnockdownsScored > 0) rows.Add(("KNOCKDOWNS", l.KnockdownsScored.ToString()));
                // Fair play (phase 10).
                rows.Add(("FOULS · REF SAW", $"{l.Fouls} · {l.FoulsSeen}"));
                if (l.Warnings > 0 || l.PointsOff > 0) rows.Add(("WARNINGS · POINTS OFF", $"{l.Warnings} · {l.PointsOff}"));
                float ry = y - 34f;
                foreach (var (k, v) in rows)
                {
                    _canvas.Text(k, new Vector2(x - 12f, ry), 10f, NeonPalette.TextDim, TextAlign.Right, 0f);
                    _canvas.Text(v, new Vector2(x + 12f, ry), 11f, NeonPalette.Bright, TextAlign.Left, 0.1f);
                    ry -= 19f;
                }
                _canvas.Text(PunchReport.Injuries(_match.Fighters[f]), new Vector2(x, ry - 8f), 9f, NeonPalette.Amber, TextAlign.Center, 0.2f);
            }
        }
    }
}
