using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Sim;
using Coachbots.Tutorial;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// HOW TO PLAY (designer 2026-12-17): the arena tutorial. Six scripted lessons from Coachbots.Tutorial, with the crew
    /// chief's cards over the match. The match stops while a card waits for the player, the bar only takes the button
    /// a card asks for, and no AI is called anywhere (the coaching break picks one of two ready-made notes and
    /// ready-made robots). Offered once on the first launch; always on the title menu.
    /// Layout, colors and wording on screen are my calls (flagged).
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private enum TutPhase { Playing, Outro, Coach, Coached, Graduate }

        private const string TutOfferedPref = "coachbots.tutorial.offered";
        private const string TutDonePref = "coachbots.tutorial.done";
        /// <summary>The lesson you were on when you left (0: none, start from the top), and the note you had picked.</summary>
        private const string TutLessonPref = "coachbots.tutorial.lesson", TutNotePref = "coachbots.tutorial.note";

        private bool _tutOn;
        private TutPhase _tutPhase;
        private int _tutIndex;
        private int _tutVariant = TutorialScript.Moving;
        private TutorialRun _tutRun;
        private float _tutOverSince = -1f;
        private Rect _tutCardRect;
        /// <summary>The first-launch offer is up on the title menu.</summary>
        private bool _tutOfferOpen;
        /// <summary>HOW TO PLAY was left halfway: carry on from there, or start over?</summary>
        private bool _tutResumeOpen;
        private int _seedBeforeTutorial;
        /// <summary>Where each bar button was last drawn (for pointing at it).</summary>
        private readonly Dictionary<OrderButton, Rect> _tutButtonRects = new Dictionary<OrderButton, Rect>();
        private Rect _tutAbilityRect;

        private void InitTutorial() => _tutOfferOpen = PlayerPrefs.GetInt(TutOfferedPref, 0) == 0;

        private static void MarkTutorialOffered()
        {
            PlayerPrefs.SetInt(TutOfferedPref, 1);
            PlayerPrefs.Save();
        }

        private void StartTutorial()
        {
            _tutOfferOpen = false;
            MarkTutorialOffered();
            if (SavedLesson > 0) { _tutResumeOpen = true; return; }
            BeginTutorial(0);
        }

        private static int SavedLesson => Mathf.Clamp(PlayerPrefs.GetInt(TutLessonPref, 0), 0, TutorialScript.LessonCount - 1);

        private void BeginTutorial(int lesson)
        {
            _tutResumeOpen = false;
            _seedBeforeTutorial = seed;
            StopOnline();
            CloseSignIn();
            _screen = NetScreen.None;
            _inSetup = false;
            _coachOpen = false;
            _paused = false;
            _tutOn = true;
            _tutVariant = lesson > 0 && PlayerPrefs.GetInt(TutNotePref, TutorialScript.Moving) == TutorialScript.Cover ? TutorialScript.Cover : TutorialScript.Moving;
            StartLesson(lesson);
        }

        private void LeaveTutorial()
        {
            _tutOn = false;
            _tutRun = null;
            _ghosts[0] = null; _ghosts[1] = null;
            seed = _seedBeforeTutorial; // the lessons have their own
            EnterTitle();
        }

        private void StartLesson(int index)
        {
            _tutIndex = index;
            PlayerPrefs.SetInt(TutLessonPref, index);
            PlayerPrefs.SetInt(TutNotePref, _tutVariant);
            PlayerPrefs.Save();
            TutorLesson lesson = TutorialScript.Lesson(index, _tutVariant);
            int variant = Array.IndexOf(lesson.Variants, TutorialScript.Rookie) >= 0 ? TutorialScript.Rookie : _tutVariant;
            _tutRun = new TutorialRun(lesson, variant);
            _match = _tutRun.Match;
            _cfg = lesson.Config;
            _arenaPicked = lesson.Arena;
            seed = lesson.Seed;
            _tutPhase = TutPhase.Playing;
            _tutOverSince = -1f;
            _paused = false;
            ResetMatchVisuals();
            _ghosts[0] = null; _ghosts[1] = null;
            TutorGhost tg = _tutRun.Ghost;
            if (tg != null)
            {
                var g = new GhostRun { Side = TutorialRun.You, Name = tg.Name + " before", Result = tg.Result, Integrity = tg.Integrity, DeathTick = tg.DeathTick };
                foreach (Vec2 p in tg.Pos) g.Pos.Add(V(p));
                g.Heading.AddRange(tg.Heading);
                _ghosts[0] = g;
                _showGhosts = true;
            }
        }

        /// <summary>After a lesson's result card: the coaching break, the next lesson, or the end.</summary>
        private void NextLessonStep()
        {
            if (_tutIndex == TutorialScript.RealFightLesson) { _tutPhase = TutPhase.Coach; _match = null; return; }
            if (_tutIndex + 1 >= TutorialScript.LessonCount)
            {
                _tutPhase = TutPhase.Graduate;
                _match = null;
                PlayerPrefs.SetInt(TutDonePref, 1);
                PlayerPrefs.SetInt(TutLessonPref, 0);
                PlayerPrefs.Save();
                return;
            }
            StartLesson(_tutIndex + 1);
        }

        // ------------------------------------------------------------ input and stepping

        private void UpdateTutorial()
        {
            Keyboard k = Keyboard.current;
            Mouse m = Mouse.current;
            bool click = m != null && m.leftButton.wasPressedThisFrame;
            Vector2 at = click ? (Vector2)_cam.ScreenToWorldPoint(m.position.ReadValue()) : Vector2.zero;
            bool go = k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame);
            bool cardClick = click && _tutCardRect.Contains(at);
            if (k != null && k.escapeKey.wasPressedThisFrame) { OpenMenu(); return; }

            switch (_tutPhase)
            {
                case TutPhase.Coach:
                    if (k != null && (k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame)) PickNote(TutorialScript.Moving);
                    else if (k != null && (k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame)) PickNote(TutorialScript.Cover);
                    else ClickNetHits();
                    return;
                case TutPhase.Coached:
                    if (go || cardClick) StartLesson(TutorialScript.RematchLesson);
                    else ClickNetHits();
                    return;
                case TutPhase.Graduate:
                    if (go || cardClick) LeaveTutorial();
                    else ClickNetHits();
                    return;
                case TutPhase.Outro:
                    if (go || cardClick) NextLessonStep();
                    else { ClickBar(); StepTutorialMatch(); }
                    return;
            }

            if (k != null && k.gKey.wasPressedThisFrame) _showGhosts = !_showGhosts;
            TutorStep s = _tutRun.Current;
            if (s != null && s.Wait == TutorWait.Continue && (go || cardClick)) _tutRun.Continue();
            else UpdateBar();
            StepTutorialMatch();
            if (_match.IsOver)
            {
                if (_tutOverSince < 0f) _tutOverSince = Time.unscaledTime;
                if (Time.unscaledTime - _tutOverSince > 1.5f) _tutPhase = TutPhase.Outro;
            }
        }

        private void StepTutorialMatch()
        {
            if (!_match.IsOver && !_tutRun.Waiting)
            {
                _accumulator += Time.deltaTime;
                int steps = 0;
                while (_accumulator >= _cfg.Dt && steps < 64)
                {
                    if (!_tutRun.Step()) { _accumulator = 0f; break; }
                    TrackGhostSplit();
                    AfterStep();
                    _accumulator -= _cfg.Dt;
                    steps++;
                }
            }
            else _accumulator = 0f;
            float simDt = _match.IsOver ? Time.deltaTime : Now - _lastParticleTime;
            _lastParticleTime = Now;
            if (simDt > 0f) { EmitContinuous(simDt); _particles.Update(simDt); }
        }

        private void PickNote(int variant)
        {
            _tutVariant = variant;
            _tutPhase = TutPhase.Coached;
        }

        /// <summary>A bar press during the tutorial: only the button the card asks for counts.</summary>
        private void TutorPress(OrderButton b, Action pressed)
        {
            if (_tutRun.Press(b)) { pressed(); return; }
            TutorWrongPress();
        }

        private void TutorAbility()
        {
            if (_tutRun.UseAbility()) { _abilityPressedAt = Time.unscaledTime; return; }
            TutorWrongPress();
        }

        private void TutorWrongPress()
        {
            TutorStep s = _tutRun.Current;
            if (s == null) Flash("NOT YET · THE CREW CHIEF WILL TELL YOU WHEN");
            else if (s.Wait == TutorWait.Button) Flash($"PRESS {KeyOf(s.Button)}  ·  {OrderButtons.Label(s.Button)}");
            else if (s.Wait == TutorWait.Ability) Flash("PRESS F  ·  YOUR ABILITY");
            else Flash("ENTER TO CONTINUE");
        }

        private string KeyOf(OrderButton b)
        {
            foreach (BarButton x in _barButtons) if (x.Order == b) return x.Key;
            foreach (DecisionButton x in _decisionButtons) if (x.Order == b) return x.Key;
            return "?";
        }

        /// <summary>Called while the bar is drawn, so a card can point at a button.</summary>
        private void NoteTutorRect(OrderButton b, Rect r) { if (_tutOn) _tutButtonRects[b] = r; }

        // ------------------------------------------------------------ drawing

        /// <summary>Screens with no match: the coaching break and the last card.</summary>
        private bool TutorialFullScreen => _tutOn && (_tutPhase == TutPhase.Coach || _tutPhase == TutPhase.Coached || _tutPhase == TutPhase.Graduate);

        private void DrawTutorialScreen()
        {
            DrawGrid();
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            _netHits.Clear();
            if (_tutPhase == TutPhase.Coach)
            {
                Rect card = DrawCard(new Vector2(w * 0.5f, h - 150f), 900f, "COACHING BREAK", "BETWEEN ROUNDS",
                    new[]
                    {
                        "BETWEEN ROUNDS YOU WRITE ROOKIE A NOTE IN PLAIN ENGLISH. THE AI READS IT, REWRITES ROOKIE'S CODE, AND YOU GET A REMATCH.",
                        "IN A REAL MATCH YOU TYPE WHATEVER YOU LIKE. THIS TIME, PICK ONE OF THESE TWO.",
                    }, null);
                for (int v = 1; v <= 2; v++)
                {
                    int pick = v;
                    var r = new Rect(w * 0.5f - 430f + (v - 1) * 450f, card.yMin - 190f, 410f, 150f);
                    _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.Teams[0], 0.06f));
                    _canvas.Rect(r.min, r.max, 1.8f, NeonPalette.WithAlpha(NeonPalette.Teams[0], 0.85f), 0.6f);
                    _canvas.Text($"{v}  ·  {TutorialScript.NoteNames[v]}", new Vector2(r.center.x, r.yMax - 30f), 14f, NeonPalette.Bright, TextAlign.Center, 0.8f);
                    float y = r.yMax - 62f;
                    foreach (string line in WrapText("\"" + TutorialScript.NoteText[v] + "\"", 10f, r.width - 40f))
                    {
                        _canvas.Text(line, new Vector2(r.center.x, y), 10f, NeonPalette.Text, TextAlign.Center, 0.3f);
                        y -= 17f;
                    }
                    _netHits.Add((r, () => PickNote(pick)));
                }
            }
            else if (_tutPhase == TutPhase.Coached)
            {
                var lines = new List<string> { $"YOUR NOTE: \"{TutorialScript.NoteText[_tutVariant]}\"", "THE AI REWROTE ROOKIE. HERE'S WHAT CHANGED:" };
                foreach (string s in TutorialScript.WhatChanged(_tutVariant)) lines.Add("• " + s);
                lines.Add("(IN THE TUTORIAL THE NEW ROOKIE IS READY-MADE. IN A REAL MATCH THE AI WRITES IT, WHICH TAKES A MINUTE OR TWO.)");
                _tutCardRect = DrawCard(new Vector2(w * 0.5f, h - 200f), 900f, "ROOKIE V2", "COACHING BREAK", lines.ToArray(), "ENTER  ·  REMATCH");
            }
            else
            {
                _tutCardRect = DrawCard(new Vector2(w * 0.5f, h - 200f), 900f, "THAT'S IT", "HOW TO PLAY", TutorialScript.Graduation, "ENTER  ·  BACK TO THE TITLE MENU");
            }
            BackButton(_netHits, "MENU  ·  ESC", OpenMenu, Icon.Menu);
        }

        /// <summary>Over the match: the pointer, the card or caption, and the result card.</summary>
        private void DrawTutorialOverlay()
        {
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            string tag = $"LESSON {_tutIndex + 1} OF {TutorialScript.LessonCount}";
            if (_tutPhase == TutPhase.Outro)
            {
                MatchResult res = _match.Result;
                bool won = res.Winner == TutorialRun.You;
                string head = res.Winner < 0 ? "DRAW" : won ? $"{_match.Robots[0].Name.ToUpperInvariant()} WINS" : $"{_match.Robots[res.Winner].Name.ToUpperInvariant()} WINS";
                var lines = new List<string> { res.Reason.ToUpperInvariant() };
                lines.AddRange(_tutRun.Lesson.Outro);
                string next = _tutIndex == TutorialScript.RealFightLesson ? "ENTER  ·  COACHING BREAK" : _tutIndex + 1 >= TutorialScript.LessonCount ? "ENTER  ·  FINISH" : "ENTER  ·  NEXT LESSON";
                _tutCardRect = DrawCard(new Vector2(w * 0.5f, h * 0.5f + 120f), 820f, head, tag, lines.ToArray(), next, won ? NeonPalette.Teams[0] : NeonPalette.Teams[1]);
                DrawTutorialHint(w);
                return;
            }

            TutorStep s = _tutRun.Current;
            if (s != null)
            {
                DrawFocus(s.Focus);
                Vector2? target = FocusPoint(s.Focus);
                bool low = target.HasValue && target.Value.y > h * 0.55f && target.Value.y < h;
                string prompt = s.Wait == TutorWait.Button ? $"PRESS {KeyOf(s.Button)}  ·  OR CLICK {OrderButtons.Label(s.Button)}"
                    : s.Wait == TutorWait.Ability ? "PRESS F  ·  OR CLICK THE ABILITY BUTTON" : "ENTER  ·  CONTINUE";
                _tutCardRect = DrawCard(new Vector2(w * 0.5f, low ? 260f : h - 24f), 860f, s.Title ?? "", tag, s.Text, prompt);
            }
            else
            {
                _tutCardRect = default;
                TutorStep c = _tutRun.Caption;
                if (c != null && Now - _tutRun.CaptionSince < 7f)
                {
                    float a = Mathf.Clamp01((7f - (Now - _tutRun.CaptionSince)) / 1f);
                    float y = 120f;
                    foreach (string line in WrapText(string.Join(" ", c.Text), 10f, 900f))
                    {
                        float tw = StrokeFont.Measure(line, 10f) * 0.5f + 10f;
                        _canvas.Backdrop(new Vector2(w * 0.5f - tw, y - 6f), new Vector2(w * 0.5f + tw, y + 14f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.85f * a));
                        _canvas.Text(line, new Vector2(w * 0.5f, y), 10f, NeonPalette.WithAlpha(NeonPalette.Amber, a), TextAlign.Center, 0.4f);
                        y -= 20f;
                    }
                }
            }
            DrawTutorialHint(w);
        }

        private void DrawTutorialHint(float w)
        {
            string ghost = _ghosts[0] != null ? "G GHOST  ·  " : "";
            _canvas.Text($"HOW TO PLAY  ·  LESSON {_tutIndex + 1} OF {TutorialScript.LessonCount}: {_tutRun.Lesson.Name.Substring(_tutRun.Lesson.Name.IndexOf('·') + 1).Trim()}  ·  {ghost}ESC MENU",
                new Vector2(w * 0.5f, _cfg.ArenaHeight + Margin + 30f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        /// <summary>A crew chief card hanging down from <paramref name="topCenter"/>. Returns its rectangle.</summary>
        private Rect DrawCard(Vector2 topCenter, float width, string title, string tag, string[] text, string prompt, Color? edge = null)
        {
            const float size = 11f, lineH = 19f, pad = 20f;
            var lines = new List<(string text, bool gap)>();
            if (text != null)
                for (int i = 0; i < text.Length; i++)
                {
                    List<string> wrapped = WrapText(text[i], size, width - pad * 2f);
                    for (int j = 0; j < wrapped.Count; j++) lines.Add((wrapped[j], i > 0 && j == 0));
                }
            float height = 46f + lines.Count * lineH + CountGaps(lines) * 6f + (prompt != null ? 34f : 10f);
            var r = new Rect(topCenter.x - width * 0.5f, topCenter.y - height, width, height);
            Color c = edge ?? NeonPalette.Amber;
            _canvas.Backdrop(r.min + Vector2.one * 2f, r.max - Vector2.one * 2f, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.94f));
            _canvas.Rect(r.min, r.max, 2f, NeonPalette.WithAlpha(c, 0.9f), 0.9f);
            _canvas.Text("CREW CHIEF", new Vector2(r.xMin + pad, r.yMax - 22f), 8f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.3f);
            _canvas.Text(title, new Vector2(r.center.x, r.yMax - 26f), 14f, NeonPalette.Bright, TextAlign.Center, 0.8f);
            _canvas.Text(tag, new Vector2(r.xMax - pad, r.yMax - 22f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            float y = r.yMax - 52f;
            foreach ((string line, bool gap) in lines)
            {
                if (gap) y -= 6f;
                _canvas.Text(line, new Vector2(r.xMin + pad, y), size, NeonPalette.Text, TextAlign.Left, 0.3f);
                y -= lineH;
            }
            if (prompt != null)
            {
                float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 4f);
                _canvas.Text(prompt, new Vector2(r.center.x, r.yMin + 12f), 9f, NeonPalette.WithAlpha(c, pulse), TextAlign.Center, 0.6f);
            }
            return r;
        }

        private static int CountGaps(List<(string, bool gap)> lines)
        {
            int n = 0;
            foreach (var l in lines) if (l.gap) n++;
            return n;
        }

        private static List<string> WrapText(string text, float size, float width)
        {
            var lines = new List<string>();
            string line = "";
            foreach (string word in text.Split(' '))
            {
                if (word.Length == 0) continue;
                string tryLine = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && StrokeFont.Measure(tryLine, size) > width) { lines.Add(line); line = word; }
                else line = tryLine;
            }
            if (line.Length > 0) lines.Add(line);
            return lines;
        }

        private Vector2? FocusPoint(TutorFocus f)
        {
            switch (f)
            {
                case TutorFocus.You: return V(_match.Robots[TutorialRun.You].Position);
                case TutorFocus.Foe: return V(_match.Robots[TutorialRun.Foe].Position);
                case TutorFocus.Zone: return _match.Zone != null ? V(_match.Zone.Center) : (Vector2?)null;
                case TutorFocus.Split: return _ghosts[0] != null && _ghosts[0].SplitTick >= 0 ? _ghosts[0].SplitAt : (Vector2?)null;
                default: return null;
            }
        }

        /// <summary>A pulsing amber marker on whatever the card talks about.</summary>
        private void DrawFocus(TutorFocus f)
        {
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 5f);
            Color c = NeonPalette.WithAlpha(NeonPalette.Amber, pulse);
            switch (f)
            {
                case TutorFocus.You:
                case TutorFocus.Foe:
                case TutorFocus.Split:
                {
                    Vector2? p = FocusPoint(f);
                    if (p.HasValue) _canvas.Circle(p.Value, f == TutorFocus.Split ? 24f : 54f, 2.2f, c, 1f, 40);
                    break;
                }
                case TutorFocus.Zone:
                    if (_match.Zone != null) _canvas.Circle(V(_match.Zone.Center), _match.Zone.Radius + 14f, 2.2f, c, 1f, 48);
                    break;
                case TutorFocus.YourPanel:
                case TutorFocus.FoePanel:
                {
                    Rect r = PanelRect(f == TutorFocus.YourPanel ? 0 : 1);
                    _canvas.Rect(r.min - Vector2.one * 4f, r.max + Vector2.one * 4f, 2.2f, c, 1f);
                    break;
                }
                case TutorFocus.Bar:
                    _canvas.Rect(new Vector2(-4f, BarBottom - 4f), new Vector2(_cfg.ArenaWidth + 4f, BarTop + 4f), 2.2f, c, 1f);
                    break;
                case TutorFocus.Button:
                {
                    TutorStep s = _tutRun.Current;
                    if (s != null && _tutButtonRects.TryGetValue(s.Button, out Rect r))
                        _canvas.Rect(r.min - Vector2.one * 4f, r.max + Vector2.one * 4f, 2.6f, c, 1.2f);
                    break;
                }
                case TutorFocus.Ability:
                    if (_tutAbilityRect.width > 0f) _canvas.Rect(_tutAbilityRect.min - Vector2.one * 4f, _tutAbilityRect.max + Vector2.one * 4f, 2.6f, c, 1.2f);
                    break;
            }
        }

        /// <summary>Where a robot's panel is drawn: a side column on a wide screen, else a top corner of the arena.</summary>
        private Rect PanelRect(int robot)
        {
            if (_sideColumns)
            {
                float camY = _cam.transform.position.y, half = _cam.orthographicSize;
                float x = robot == 0 ? -Margin - ColumnWidth + 8f : _cfg.ArenaWidth + Margin + 8f;
                return new Rect(x, camY - half + 8f, ColumnWidth - 16f, half * 2f - 16f);
            }
            return robot == 0 ? new Rect(10f, _cfg.ArenaHeight - 230f, 340f, 220f) : new Rect(_cfg.ArenaWidth - 350f, _cfg.ArenaHeight - 230f, 340f, 220f);
        }

        // ------------------------------------------------------------ the first-launch offer (on the title menu)

        private void DrawTutorialOffer(Vector2 c)
        {
            _netHits.Clear();
            var r = new Rect(c.x - 320f, c.y - 90f, 640f, 180f);
            _canvas.Hush(r.min, r.max, 0f);
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.9f));
            _canvas.Rect(r.min, r.max, 2f, NeonPalette.Amber, 1f);
            Rect yes = new Rect(c.x - 290f, r.yMin + 28f, 285f, 58f), no = new Rect(c.x + 5f, r.yMin + 28f, 285f, 58f);
            if (_tutResumeOpen)
            {
                int lesson = SavedLesson;
                _canvas.Text("CARRY ON?", new Vector2(c.x, r.yMax - 58f), 22f, NeonPalette.Bright, TextAlign.Center, 1f);
                NetButton(yes, $"LESSON {lesson + 1}/{TutorialScript.LessonCount}", NeonPalette.Amber, true, () => BeginTutorial(lesson), true, 13f, Icon.Play, "WHERE YOU STOPPED LAST TIME  ·  ENTER");
                NetButton(no, "START OVER", NeonPalette.Text, true, () => BeginTutorial(0), false, 13f, Icon.Retry, "S");
                NetButton(new Rect(r.xMin + 12f, r.yMax - 48f, 48f, 36f), null, NeonPalette.TextDim, true, () => _tutResumeOpen = false, false, 13f, Icon.Back, "BACK  ·  ESC");
                return;
            }
            _canvas.Text("FIRST TIME HERE?", new Vector2(c.x, r.yMax - 58f), 22f, NeonPalette.Bright, TextAlign.Center, 1f);
            NetButton(yes, "HOW TO PLAY", NeonPalette.Amber, true, StartTutorial, true, 13f, Icon.Question, "SIX SHORT MATCHES, ABOUT 12 MINUTES  ·  ENTER");
            NetButton(no, "NOT NOW", NeonPalette.TextDim, true, DismissTutorialOffer, false, 13f, Icon.Cross, "IT STAYS ON THE TITLE MENU, UNDER THE QUESTION MARK  ·  ESC");
        }

        private void DismissTutorialOffer()
        {
            _tutOfferOpen = false;
            MarkTutorialOffered();
        }

        /// <summary>The offer's keys. True while it is up (the title menu then takes no other input).</summary>
        private bool UpdateTutorialOffer(Keyboard k)
        {
            if (_tutResumeOpen)
            {
                if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) BeginTutorial(SavedLesson);
                else if (k != null && k.sKey.wasPressedThisFrame) BeginTutorial(0);
                else if (k != null && k.escapeKey.wasPressedThisFrame) _tutResumeOpen = false;
                else ClickNetHits();
                return true;
            }
            if (!_tutOfferOpen) return false;
            if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) { StartTutorial(); return true; }
            if (k != null && k.escapeKey.wasPressedThisFrame) { DismissTutorialOffer(); return true; }
            ClickNetHits();
            return true;
        }
    }
}
