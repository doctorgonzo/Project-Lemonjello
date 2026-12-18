using System;
using System.Collections.Generic;
using System.Text;
using Coachbots.Api;
using Coachbots.Audio;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// What the match setup remembers between runs (picks, arena, mode, sliders, format, ability, seed), the seed box, and
    /// the BOT LIBRARY screen, where AI-written bots are renamed and deleted.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        // ============================================================ the setup, remembered

        private const string SetupPref = "coachbots.setup";
        private bool _setupLoaded;

        [Serializable]
        private sealed class SavedSetup
        {
            // Bots and the arena by name, not by place in a list that changes. Empty = RANDOM.
            public string[] bots = { "", "", "", "" };
            public string arena = "";
            public int mode, drones, bestOf = 1, ability, seed = 1;
            public float moving, still;
            public bool throughCover;
        }

        private void SaveSetup()
        {
            if (!_setupLoaded) return;
            var s = new SavedSetup
            {
                arena = _arenaSel == 0 ? "" : _arenas[_arenaSel - 1].Name, mode = _mode, drones = _droneCount, bestOf = _seriesBestOf,
                ability = (int)_abilitySel[HumanRobot], seed = seed, moving = _radarMoving, still = _radarStill, throughCover = _radarThroughCover,
            };
            for (int i = 0; i < 4; i++) s.bots[i] = _botSel[i] == 0 ? "" : Library.Bots[_botSel[i] - 1].Id;
            PlayerPrefs.SetString(SetupPref, JsonUtility.ToJson(s));
            PlayerPrefs.Save();
        }

        private void LoadSetup()
        {
            if (_setupLoaded) return;
            _setupLoaded = true;
            string json = PlayerPrefs.GetString(SetupPref, "");
            if (json.Length == 0) return;
            SavedSetup s;
            try { s = JsonUtility.FromJson<SavedSetup>(json); }
            catch (Exception) { return; }
            if (s == null) return;
            for (int i = 0; i < 4 && s.bots != null && i < s.bots.Length; i++)
                _botSel[i] = string.IsNullOrEmpty(s.bots[i]) ? 0 : Library.Bots.FindIndex(b => b.Id == s.bots[i]) + 1; // a bot that's gone: RANDOM
            for (int i = 0; i < _arenas.Count; i++) if (_arenas[i].Name == s.arena) _arenaSel = i + 1;
            _mode = Mathf.Clamp(s.mode, ModeDuel, ModeTeams);
            _droneCount = Mathf.Clamp(s.drones, 0, MaxDrones);
            _seriesBestOf = RobotCount == 2 && Array.IndexOf(SeriesFormats, s.bestOf) >= 0 ? s.bestOf : 1;
            if (Enum.IsDefined(typeof(AbilityType), s.ability)) _abilitySel[HumanRobot] = (AbilityType)s.ability;
            _radarMoving = Mathf.Clamp(s.moving, MovingMin, MovingMax);
            _radarStill = Mathf.Clamp(s.still, StillMin, StillMax);
            _radarThroughCover = s.throughCover;
            seed = Mathf.Clamp(s.seed, 0, MaxSeed);
        }

        // ------------------------------------------------------------ the seed box

        private const int FocusSeed = 13, FocusLibrary = 14, MaxSeed = 999999999;
        /// <summary>The next digit starts a new number instead of adding to the one shown.</summary>
        private bool _seedFresh = true;

        /// <summary>Typing on the setup screen: digits go into the seed wherever the focus is. True if it took the character.</summary>
        private bool SetupTextInput(char ch)
        {
            if (!_inSetup || _coachOpen || _tutOn || _screen != NetScreen.None) return false;
            if (_libraryOpen) return LibraryTextInput(ch);
            if (ch == '\b' && _focus == FocusSeed) { seed /= 10; _seedFresh = false; return true; }
            if (ch < '0' || ch > '9') return false;
            if (_focus != FocusSeed) { _focus = FocusSeed; _seedFresh = true; }
            long n = (_seedFresh ? 0 : seed) * 10L + (ch - '0');
            if (n <= MaxSeed) seed = (int)n;
            _seedFresh = false;
            return true;
        }

        private void RollSeed() { seed = new System.Random().Next(1, 1000000); _seedFresh = true; }

        private void DrawSeedRow(float cx)
        {
            bool f = _focus == FocusSeed;
            var box = new Rect(cx - 88f, 70f, 176f, 34f);
            Color c = f ? NeonPalette.Bright : NeonPalette.Text;
            _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(c, f ? 0.10f : 0.03f));
            _canvas.Rect(box.min, box.max, f ? 1.8f : 1f, NeonPalette.WithAlpha(c, f ? 0.9f : 0.35f), f ? 0.8f : 0.2f);
            bool caret = f && (int)(Time.unscaledTime * 2f) % 2 == 0;
            _canvas.Text($"{seed}{(caret ? "_" : "")}", new Vector2(box.xMin + 14f, box.center.y - StrokeFont.Size(11f) * 0.5f), 11f, c, TextAlign.Left, f ? 0.7f : 0.3f);
            _hits.Add((box, () => { _focus = FocusSeed; _seedFresh = true; }));
            Tip(box, "THE MATCH'S SEED: THE SAME NUMBER PLAYS THE SAME MATCH. TYPE ONE", f);
            PutButton(_hits, new Rect(cx + 98f, 70f, 62f, 34f), Icon.Dice, null, "A NEW SEED", NeonPalette.Text, true, () => { _focus = FocusSeed; RollSeed(); });
        }

        // ============================================================ the library

        private const int LibraryRows = 9, MaxBotName = 24;
        private bool _libraryOpen;
        private int _libraryFocus, _libraryFirst;
        private string _libraryNote = "";
        private StringBuilder _renaming;
        /// <summary>DELETE was pressed once on this bot; pressing it again within a few seconds does it.</summary>
        private string _deleteArmed;
        private float _deleteArmedUntil;

        private List<BotRecord> SavedBots => Library.Bots.FindAll(b => !b.IsSample);

        private void OpenLibrary()
        {
            _libraryOpen = true;
            _libraryFocus = _libraryFirst = 0;
            _libraryNote = "";
            _renaming = null;
            _deleteArmed = null;
        }

        private bool LibraryTextInput(char ch)
        {
            if (_renaming == null) return false;
            if (ch == '\b') { if (_renaming.Length > 0) _renaming.Length--; return true; }
            if (_renaming.Length < MaxBotName && (ch <= 'z' && char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '\'' || ch == '.' || ch == '!')) _renaming.Append(ch);
            return true;
        }

        private void UpdateLibrary()
        {
            List<BotRecord> bots = SavedBots;
            Keyboard k = Keyboard.current;
            bool enter = k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
            if (_renaming != null)
            {
                if (k != null && k.escapeKey.wasPressedThisFrame) { _renaming = null; return; }
                if (enter) { FinishRename(); return; }
                ClickNetHits();
                return;
            }
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { _libraryOpen = false; return; }
                if (k.downArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame) _libraryFocus++;
                if (k.upArrowKey.wasPressedThisFrame) _libraryFocus--;
                if (k.pageDownKey.wasPressedThisFrame) _libraryFocus += LibraryRows;
                if (k.pageUpKey.wasPressedThisFrame) _libraryFocus -= LibraryRows;
            }
            Mouse m = Mouse.current;
            float wheel = m != null ? m.scroll.ReadValue().y : 0f;
            if (wheel != 0f) _libraryFocus -= Math.Sign(wheel);
            _libraryFocus = Mathf.Clamp(_libraryFocus, 0, Mathf.Max(0, bots.Count - 1));
            _libraryFirst = Mathf.Clamp(_libraryFirst, Mathf.Max(0, _libraryFocus - LibraryRows + 1), _libraryFocus);
            if (bots.Count > 0 && k != null)
            {
                if (enter || k.rKey.wasPressedThisFrame) { StartRename(bots[_libraryFocus]); return; }
                if (k.deleteKey.wasPressedThisFrame) { PressDelete(bots[_libraryFocus]); return; }
            }
            ClickNetHits();
        }

        private void StartRename(BotRecord b)
        {
            _libraryFocus = SavedBots.IndexOf(b);
            _deleteArmed = null;
            _libraryNote = "";
            _renaming = new StringBuilder(b.Name);
        }

        private void FinishRename()
        {
            List<BotRecord> bots = SavedBots;
            if (_renaming == null || _libraryFocus >= bots.Count) { _renaming = null; return; }
            string name = _renaming.ToString().Trim();
            if (name.Length == 0) { _libraryNote = "IT NEEDS A NAME"; Sfx(SfxId.Error); return; }
            string problem = Library.Rename(bots[_libraryFocus], name);
            _renaming = null;
            SayLibrary(problem, $"RENAMED TO {name.ToUpperInvariant()}");
        }

        private void PressDelete(BotRecord b)
        {
            _libraryFocus = SavedBots.IndexOf(b);
            foreach (CoachSlot s in _slots)
                if (s.State == CoachState.Waiting) { SayLibrary("THE AI IS STILL WRITING A BOT  ·  DELETE ONCE IT'S DONE", ""); return; }
            if (_deleteArmed != b.Id || Time.unscaledTime > _deleteArmedUntil)
            {
                _deleteArmed = b.Id;
                _deleteArmedUntil = Time.unscaledTime + 4f;
                _libraryNote = "";
                return;
            }
            _deleteArmed = null;
            string problem = DeleteBot(b);
            SayLibrary(problem, $"{b.Name.ToUpperInvariant()} IS DELETED  ·  ITS FILES ARE IN THE \"DELETED BOTS\" FOLDER");
        }

        private void SayLibrary(string problem, string done)
        {
            _libraryNote = (problem ?? done).ToUpperInvariant();
            if (problem != null) Sfx(SfxId.Error);
        }

        /// <summary>Takes a bot out of the library; whoever had it picked gets the version it came from. Null, or what went wrong.</summary>
        private string DeleteBot(BotRecord b)
        {
            // The picks are places in the library's list, which is about to close up: remember who they are meanwhile.
            BotRecord heir = Library.ParentOf(b) ?? Library.Bots[0];
            var sel = new BotRecord[4];
            var picked = new BotRecord[4];
            for (int i = 0; i < 4; i++)
            {
                sel[i] = _botSel[i] == 0 ? null : Library.Bots[_botSel[i] - 1];
                picked[i] = Library.Bots[_botPicked[i]];
            }
            string problem = Library.Delete(b);
            if (problem != null) return problem;
            for (int i = 0; i < 4; i++)
            {
                _botSel[i] = sel[i] == null ? 0 : Library.IndexOf(sel[i] == b ? heir : sel[i]) + 1;
                _botPicked[i] = Library.IndexOf(picked[i] == b ? heir : picked[i]);
                if (_slots[i].Result == b) { _slots[i].Result = null; _slots[i].State = CoachState.Editing; }
            }
            SaveSetup();
            return null;
        }

        private void DrawLibrary()
        {
            _netHits.Clear();
            DrawGrid();
            float w = _cfg.ArenaWidth, cx = w * 0.5f;
            List<BotRecord> bots = SavedBots;
            ScreenIcon(Icon.Library);
            if (bots.Count == 0)
                _canvas.Text("NONE YET  ·  COACH A ROBOT AND IT LANDS HERE", new Vector2(cx, 560f), 12f, NeonPalette.Text, TextAlign.Center, 0.4f);

            const float rowH = 62f;
            float y = 780f;
            for (int i = _libraryFirst; i < bots.Count && i < _libraryFirst + LibraryRows; i++, y -= rowH)
            {
                BotRecord b = bots[i];
                int at = i;
                bool f = i == _libraryFocus, typing = f && _renaming != null;
                var r = new Rect(100f, y - rowH + 6f, w - 200f, rowH - 6f);
                Color c = f ? NeonPalette.Bright : NeonPalette.Text;
                _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, f ? 0.08f : 0.03f));
                _canvas.Rect(r.min, r.max, f ? 2f : 1f, NeonPalette.WithAlpha(c, f ? 0.9f : 0.35f), f ? 0.7f : 0.2f);
                string name = typing ? _renaming.ToString().ToUpperInvariant() + ((int)(Time.unscaledTime * 2f) % 2 == 0 ? "_" : " ") : b.Name.ToUpperInvariant();
                _canvas.Text(name, new Vector2(r.xMin + 22f, r.center.y - StrokeFont.Size(15f) * 0.5f), 15f, typing ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, 0.6f);
                Rect one = new Rect(r.xMax - 152f, r.yMin + 8f, 66f, r.height - 16f), two = new Rect(r.xMax - 76f, r.yMin + 8f, 66f, r.height - 16f);
                if (b.SaveProblem != null)
                {
                    var warn = new Rect(r.xMax - 210f, r.yMin + 8f, 48f, r.height - 16f);
                    DrawIcon(Icon.Warning, warn.center, 12f, NeonPalette.Amber, 0.7f);
                    Tip(warn, $"NOT SAVED: {b.SaveProblem}");
                }
                if (typing)
                {
                    NetButton(one, null, NeonPalette.Energy, true, FinishRename, true, 10f, Icon.Check, "KEEP THE NAME  ·  ENTER");
                    NetButton(two, null, NeonPalette.TextDim, true, () => _renaming = null, false, 10f, Icon.Cross, "ESC");
                }
                else if (_renaming == null)
                {
                    bool armed = _deleteArmed == b.Id && Time.unscaledTime < _deleteArmedUntil;
                    NetButton(one, null, NeonPalette.Energy, true, () => StartRename(b), false, 10f, Icon.Pencil, "RENAME  ·  ENTER");
                    NetButton(two, armed ? "SURE?" : null, armed ? NeonPalette.Red : NeonPalette.Amber, true, () => PressDelete(b), armed, 10f, armed ? Icon.None : Icon.Trash, armed ? null : "DELETE  ·  DEL TWICE");
                    _netHits.Add((r, () => _libraryFocus = at));
                    string notes = b.Notes.Count == 1 ? "1 NOTE" : $"{b.Notes.Count} NOTES";
                    Tip(r, $"VERSION {b.Version} OF {b.BaseName.ToUpperInvariant()}, FROM {notes}\n{b.Blurb}", f);
                }
            }

            if (bots.Count > LibraryRows)
            {
                int last = Mathf.Min(_libraryFirst + LibraryRows, bots.Count);
                DrawPager(cx, 170f, _libraryFirst, last, bots.Count, PageLibrary);
            }
            if (_libraryNote.Length > 0) _canvas.Text(_libraryNote, new Vector2(cx, 110f), 11f, NeonPalette.Amber, TextAlign.Center, 0.4f);
            BackButton(_netHits, "BACK  ·  ESC", () => { _renaming = null; _libraryOpen = false; });
        }

        /// <summary>"1-9 / 23" between two arrows.</summary>
        private void DrawPager(float cx, float y, int first, int last, int count, Action<int> page)
        {
            _canvas.Text($"{first + 1}-{last} / {count}", new Vector2(cx, y - StrokeFont.Size(11f) * 0.5f), 11f, NeonPalette.Text, TextAlign.Center, 0.3f);
            NetButton(new Rect(cx - 170f, y - 18f, 62f, 36f), null, NeonPalette.Energy, first > 0, () => page(-1), false, 10f, Icon.Left, "PAGE UP");
            NetButton(new Rect(cx + 108f, y - 18f, 62f, 36f), null, NeonPalette.Energy, last < count, () => page(1), false, 10f, Icon.Right, "PAGE DOWN");
        }

        private void PageLibrary(int dir)
        {
            int count = SavedBots.Count;
            _libraryFirst = Mathf.Clamp(_libraryFirst + dir * LibraryRows, 0, Mathf.Max(0, count - LibraryRows));
            _libraryFocus = Mathf.Clamp(_libraryFocus, _libraryFirst, Mathf.Min(count, _libraryFirst + LibraryRows) - 1);
        }
    }
}
