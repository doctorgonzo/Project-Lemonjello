using System.Collections.Generic;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch!'s modes and the computer's corner (phase 7). The menu: CAREER (the ladder of six original opponents, each
    /// needing different advice, the last a 5-round title fight; progress kept on this machine) or EXHIBITION (pick any
    /// opponent). Before each fight a short corner scene: your fighter has heard about the opponent and you talk the plan.
    /// The other corner is audible: every change of plan comes with a bark you hear and see, a fair tell.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const string CareerKey = "punch.career.beaten";
        private const float PreFightSeconds = 25f;

        private enum Screen { Menu, Fight, Lobby }
        private enum MenuItem { Career, Exhibition, Online, Spectate, Back }
        private const int MenuItems = 5;

        private Screen _screen = Screen.Menu;
        private MenuItem _menuItem;
        private int _exhibitionPick;
        private bool _career;
        private PunchStyle _opponent = PunchStyle.Standard;
        private PunchCpuCorner _cpu;
        private float _preFightLeft;
        private string _rivalBark = "";
        private float _rivalBarkUntil;
        private AudioSource _rivalOut;

        private static int CareerBeaten
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(CareerKey, 0), 0, PunchOpponents.Ladder().Count);
            set { PlayerPrefs.SetInt(CareerKey, value); PlayerPrefs.Save(); }
        }

        /// <summary>Exhibition choices: the ordinary rival, then the ladder.</summary>
        private static List<PunchStyle> ExhibitionChoices()
        {
            var list = new List<PunchStyle> { PunchStyle.Standard };
            list.AddRange(PunchOpponents.Ladder());
            return list;
        }

        // ------------------------------------------------------------ menu

        private void MenuKeys(Keyboard k)
        {
            if (k.upArrowKey.wasPressedThisFrame || k.wKey.wasPressedThisFrame) _menuItem = (MenuItem)(((int)_menuItem + MenuItems - 1) % MenuItems);
            if (k.downArrowKey.wasPressedThisFrame || k.sKey.wasPressedThisFrame) _menuItem = (MenuItem)(((int)_menuItem + 1) % MenuItems);
            int n = ExhibitionChoices().Count;
            if (_menuItem == MenuItem.Exhibition)
            {
                if (k.leftArrowKey.wasPressedThisFrame || k.aKey.wasPressedThisFrame) _exhibitionPick = (_exhibitionPick + n - 1) % n;
                if (k.rightArrowKey.wasPressedThisFrame || k.dKey.wasPressedThisFrame) _exhibitionPick = (_exhibitionPick + 1) % n;
                if (k.tKey.wasPressedThisFrame) _title = !_title;
            }
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame)
            {
                switch (_menuItem)
                {
                    case MenuItem.Career: StartCareerFight(); break;
                    case MenuItem.Exhibition: StartFight(ExhibitionChoices()[_exhibitionPick], _title, false); break;
                    case MenuItem.Online: OpenOnline(); break;
                    case MenuItem.Spectate: OpenSpectator(); break;
                    default: PunchLaunch.BackToArena(); break;
                }
            }
            if (k.escapeKey.wasPressedThisFrame) PunchLaunch.BackToArena();
#if UNITY_EDITOR
            // Developer shortcut: Alt+R clears the career.
            if (k.altKey.isPressed && k.rKey.wasPressedThisFrame) { CareerBeaten = 0; Note("CAREER RESET"); }
#endif
        }

        private void StartCareerFight()
        {
            List<PunchStyle> ladder = PunchOpponents.Ladder();
            int next = Mathf.Min(CareerBeaten, ladder.Count - 1);
            StartFight(ladder[next], next == ladder.Count - 1, true);
        }

        // ------------------------------------------------------------ starting over

        private float _newCareerUntil;

        /// <summary>The champion starts again from the bottom of the ladder. It clears what was won, so it asks once more.</summary>
        private string NewCareerLabel => Time.unscaledTime < _newCareerUntil ? "START OVER?" : "NEW CAREER";

        private void NewCareer()
        {
            if (Time.unscaledTime >= _newCareerUntil) { _newCareerUntil = Time.unscaledTime + 4f; return; }
            _newCareerUntil = 0f;
            CareerBeaten = 0;
            StartCareerFight();
        }

        private void StartFight(PunchStyle opponent, bool title, bool career)
        {
            _opponent = opponent;
            _title = title;
            _career = career;
            CloseSpectator();
            _screen = Screen.Fight;
            NewFight();
        }

        private void ToMenu()
        {
            _screen = Screen.Menu;
            CloseSpectator();
            if (_inCorner) EndCorner();
            _preFightLeft = 0f;
            _sayQueue.Clear();
        }

        private void DrawMenu()
        {
            float halfW = HalfW;
            _canvas.FillRect(new Vector2(-halfW, -540f), new Vector2(halfW, 540f), NeonPalette.WithAlpha(NeonPalette.Background.linear, 0.6f));
            _canvas.Text("PUNCH!", new Vector2(0f, 360f), 84f, NeonPalette.Amber, TextAlign.Center, 1.5f);
            _canvas.Text("YOU'RE THE CORNER. SHOUT, AND YOUR FIGHTER LISTENS.", new Vector2(0f, 312f), 13f, NeonPalette.Text, TextAlign.Center, 0.3f);

            List<PunchStyle> ladder = PunchOpponents.Ladder();
            int beaten = CareerBeaten;
            // The ladder, left: who's beaten, who's next, who's locked.
            Vector2 lmin = new Vector2(-760f, -300f), lmax = new Vector2(-40f, 250f);
            MenuPanel(lmin, lmax, MenuItem.Career, StartCareerFight);
            bool careerOn = _menuItem == MenuItem.Career;
            _canvas.Text(beaten >= ladder.Count ? "CAREER  ·  CHAMPION" : "CAREER", new Vector2(lmin.x + 28f, lmax.y - 40f), 20f, careerOn ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, careerOn ? 0.8f : 0.3f);
            float y = lmax.y - 90f;
            int about = Mathf.Min(beaten, ladder.Count - 1); // whose scouting shows: the next man's, or the one under the pointer
            for (int i = 0; i <= beaten && i < ladder.Count; i++) if (_pointerOk && Hover(new Rect(lmin.x, lmax.y - 124f - i * 72f, lmax.x - lmin.x, 72f))) about = i;
            for (int i = 0; i < ladder.Count; i++)
            {
                PunchStyle s = ladder[i];
                bool done = i < beaten, next = i == Mathf.Min(beaten, ladder.Count - 1) && beaten < ladder.Count, locked = i > beaten;
                Color c = done ? NeonPalette.Teams[0] : next ? NeonPalette.Bright : NeonPalette.TextDim;
                string mark = done ? "WON" : next ? "NEXT" : "";
                _canvas.Text($"{i + 1}", new Vector2(lmin.x + 34f, y), 14f, c, TextAlign.Center, 0.2f);
                _canvas.Text(locked ? "???" : s.Name + (s.Nickname.Length > 0 ? $"  \"{s.Nickname}\"" : "") + (i == ladder.Count - 1 ? "  ·  TITLE" : ""),
                    new Vector2(lmin.x + 64f, y), 14f, c, TextAlign.Left, next ? 0.4f : 0.1f);
                if (mark.Length > 0) _canvas.Text(mark, new Vector2(lmax.x - 28f, y), 10f, done ? NeonPalette.Teams[0] : NeonPalette.Amber, TextAlign.Right, 0.2f);
                if (i == about) Wrapped(s.Scouting.ToUpperInvariant(), new Vector2(lmin.x + 64f, y - 20f), 11f, lmax.x - lmin.x - 92f, 16f, NeonPalette.TextDim, TextAlign.Left);
                y -= 72f;
            }

            if (beaten >= ladder.Count) Button(new Rect(lmax.x - 208f, lmax.y - 56f, 180f, 34f), NewCareerLabel, NeonPalette.Amber, NewCareer, true, 12f);

            // Exhibition and back, right.
            Vector2 rmin = new Vector2(40f, -10f), rmax = new Vector2(760f, 250f);
            MenuPanel(rmin, rmax, MenuItem.Exhibition, null);
            bool exOn = _menuItem == MenuItem.Exhibition;
            PunchStyle pick = ExhibitionChoices()[_exhibitionPick];
            _canvas.Text("EXHIBITION", new Vector2(rmin.x + 28f, rmax.y - 40f), 20f, exOn ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, exOn ? 0.8f : 0.3f);
            float rcx = (rmin.x + rmax.x) * 0.5f;
            int choices = ExhibitionChoices().Count;
            _canvas.Text(pick.Name, new Vector2(rcx, rmax.y - 110f), 22f, NeonPalette.Teams[1], TextAlign.Center, 0.6f);
            Button(Box(rmin.x + 60f, rmax.y - 102f, 56f, 44f), "<", NeonPalette.Teams[1], () => { _menuItem = MenuItem.Exhibition; _exhibitionPick = (_exhibitionPick + choices - 1) % choices; }, true, 20f);
            Button(Box(rmax.x - 60f, rmax.y - 102f, 56f, 44f), ">", NeonPalette.Teams[1], () => { _menuItem = MenuItem.Exhibition; _exhibitionPick = (_exhibitionPick + 1) % choices; }, true, 20f);
            Wrapped(pick.Scouting.ToUpperInvariant(), new Vector2(rcx, rmax.y - 143f), 11f, 640f, 16f, NeonPalette.TextDim, TextAlign.Center);
            Button(Box(rcx - 110f, rmax.y - 205f, 230f, 40f), _title ? "TITLE FIGHT · 5 ROUNDS" : "3 ROUNDS", NeonPalette.Bright, () => { _menuItem = MenuItem.Exhibition; _title = !_title; }, true, 11f, _title);
            Button(Box(rcx + 150f, rmax.y - 205f, 160f, 40f), "FIGHT", NeonPalette.Amber, () => StartFight(ExhibitionChoices()[_exhibitionPick], _title, false), true, 16f);
            Vector2 omin = new Vector2(40f, -140f), omax = new Vector2(760f, -40f);
            MenuPanel(omin, omax, MenuItem.Online, OpenOnline);
            bool onOn = _menuItem == MenuItem.Online;
            _canvas.Text("ONLINE", new Vector2(omin.x + 28f, omax.y - 40f), 20f, onOn ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, onOn ? 0.8f : 0.3f);
            _canvas.Text("COACH AGAINST ANOTHER CORNER, OR WATCH A FIGHT", new Vector2(omin.x + 28f, omax.y - 74f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);
            Vector2 smin = new Vector2(40f, -260f), smax = new Vector2(760f, -160f);
            MenuPanel(smin, smax, MenuItem.Spectate, OpenSpectator);
            bool spOn = _menuItem == MenuItem.Spectate;
            _canvas.Text("SPECTATE  ·  THE BOOK", new Vector2(smin.x + 28f, smax.y - 40f), 20f, spOn ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, spOn ? 0.8f : 0.3f);
            _canvas.Text($"WATCH, AND BET PLAY CHIPS  ·  YOU HAVE {LoadWallet().Chips:N0}", new Vector2(smin.x + 28f, smax.y - 74f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);
            Vector2 bmin = new Vector2(40f, -440f), bmax = new Vector2(760f, -280f);
            MenuPanel(bmin, bmax, MenuItem.Back, () => PunchLaunch.BackToArena());
            bool backOn = _menuItem == MenuItem.Back;
            _canvas.Text("BACK TO THE ARENA", new Vector2(bmin.x + 28f, bmax.y - 40f), 20f, backOn ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Left, backOn ? 0.8f : 0.3f);
            _canvas.Text("HOW TO PLAY: HOLD THE SHOUT BUTTON (OR V) IN THE ROUND.", new Vector2(bmin.x + 28f, bmax.y - 76f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);
            _canvas.Text("BETWEEN ROUNDS, HOLD IT AND TALK IT THROUGH WITH YOUR FIGHTER.", new Vector2(bmin.x + 28f, bmax.y - 100f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);
            _canvas.Text("LISTEN TO THE OTHER CORNER: THEY SHOUT THEIR PLAN.", new Vector2(bmin.x + 28f, bmax.y - 124f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);

            if (Time.unscaledTime < _noteUntil) _canvas.Text(_note, new Vector2(0f, -462f), 13f, NeonPalette.Amber, TextAlign.Center, 0.5f);
            _canvas.Text("CLICK TO CHOOSE  ·  KEYS WORK TOO: ARROWS, ENTER, ESC", new Vector2(0f, -490f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            _canvas.Text(BuildInfo.Label, new Vector2(-HalfW + 24f, -520f), 8f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), TextAlign.Left, 0f);
        }

        /// <summary>A menu panel: hovering picks it, clicking it does its thing (null: its own buttons do).</summary>
        private void MenuPanel(Vector2 min, Vector2 max, MenuItem item, System.Action action)
        {
            Rect r = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (_pointerMoved && Hover(r)) _menuItem = item;
            Panel(min, max);
            if (_menuItem == item) _canvas.Rect(min, max, 2.5f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.8f);
            if (action != null) HitArea(r, action);
        }

        // ------------------------------------------------------------ the other corner

        private void SetUpRivalVoice()
        {
            _rivalOut = gameObject.AddComponent<AudioSource>();
            _rivalOut.playOnAwake = false;
            _rivalOut.volume = 0.55f * VoiceVolume;
            _rivalOut.panStereo = 0.45f; // across the ring
        }

        /// <summary>The other corner shouts: shown under their fighter and heard, in a thinner voice than yours.</summary>
        private void RivalBark(CornerLine bark)
        {
            if (string.IsNullOrEmpty(bark.Text)) return;
            _rivalBark = bark.Text.ToUpperInvariant();
            _rivalBarkUntil = Time.unscaledTime + 3.5f;
            string ph = Speech.Clean(bark.Phonemes);
            if (ph == null || _rivalOut == null) return;
            int seed = bark.Text.GetHashCode();
            float[] crunched = Grunge(Speech.Say(ph, false, seed, 128f, 1.35f), seed);
            AudioClip clip = AudioClip.Create("punch-rival", crunched.Length, 1, Speech.Rate, false);
            clip.SetData(crunched, 0);
            if (_rivalOut.clip != null && _rivalOut.clip.name == "punch-rival") Destroy(_rivalOut.clip);
            _rivalOut.clip = clip;
            _rivalOut.volume = VoiceGain(0.55f);
            _rivalOut.Play();
        }

        /// <summary>Each fight tick: the other corner may change the plan mid-round (and says so).</summary>
        private void RivalCornerTick()
        {
            if (_cpu == null) return;
            if (_cpu.During(_match, out CornerLine bark) != null) RivalBark(bark);
        }

        /// <summary>The other corner's plan for the next round, at the end of the break.</summary>
        private void RivalNextRound()
        {
            if (_cpu == null) return;
            PunchOrders plan = _cpu.PlanFor(_match, _match.Round + 1, out CornerLine bark);
            _match.GiveOrders(1, plan, out _);
            RivalBark(bark);
        }

        /// <summary>The other corner's last shout, over their fighter's side of the screen for a few seconds.</summary>
        private void DrawRivalBark()
        {
            if (string.IsNullOrEmpty(_rivalBark) || _match.IsOver) return;
            float left = _rivalBarkUntil - Time.unscaledTime;
            if (left <= 0f) return;
            float a = Mathf.Clamp01(left / 0.5f);
            Vector2 at = new Vector2(HalfW - 330f, 250f);
            _canvas.Text(Coaching ? "THEIR CORNER" : _me == 0 ? "BLUE CORNER" : "RED CORNER", at + new Vector2(0f, 24f), 9f, NeonPalette.WithAlpha(NeonPalette.TextDim, a), TextAlign.Center, 0f);
            _canvas.Text("\"" + _rivalBark + "\"", at, 15f, NeonPalette.WithAlpha(NeonPalette.Teams[1 - _me], a), TextAlign.Center, 0.6f * a);
        }

        /// <summary>The scouting card in the pre-fight corner.</summary>
        private void DrawScouting(Vector2 min, Vector2 max)
        {
            Panel(min, max);
            float x = min.x + 24f, y = max.y - 34f;
            _canvas.Text("SCOUTING", new Vector2(x, y), 13f, NeonPalette.Teams[1 - _me], TextAlign.Left, 0.4f);
            _canvas.Text(_opponent.Name, new Vector2(x, y - 36f), 18f, NeonPalette.Bright, TextAlign.Left, 0.4f);
            y -= 70f;
            foreach (string w in Wrap(_opponent.Scouting.ToUpperInvariant(), 11f, max.x - min.x - 48f)) { _canvas.Text(w, new Vector2(x, y), 11f, NeonPalette.Text, TextAlign.Left, 0.1f); y -= Row(18f); }
            if (_match.Ref != null)
            {
                // Phase 10: who's reffing, and what that means.
                y -= 10f;
                _canvas.Text($"REFEREE: {_match.Ref.Name}", new Vector2(x, y), 11f, NeonPalette.Amber, TextAlign.Left, 0.2f); y -= Row(18f);
                foreach (string w in Wrap(PunchReferee.Describe(_match.Ref.Kind), 10f, max.x - min.x - 48f)) { _canvas.Text(w, new Vector2(x, y), 10f, NeonPalette.TextDim, TextAlign.Left, 0f); y -= Row(16f); }
            }
            _canvas.Text(_title ? "TITLE FIGHT  ·  5 ROUNDS" : $"{_match.RoundsTotal} ROUNDS", new Vector2(max.x - 24f, max.y - 34f), 11f, NeonPalette.Amber, TextAlign.Right, 0.2f);
        }

        // ------------------------------------------------------------ career result

        /// <summary>Called once when a fight ends: a career win moves you up the ladder.</summary>
        private void FightEnded()
        {
            if (!_career || _match.Result == null || _match.Result.Winner != 0) return;
            List<PunchStyle> ladder = PunchOpponents.Ladder();
            int idx = ladder.FindIndex(s => s.Id == _opponent.Id);
            if (idx >= 0 && idx == CareerBeaten) CareerBeaten = idx + 1;
        }

        private string CareerLine()
        {
            if (Online) return "";
            if (!_career) return "";
            List<PunchStyle> ladder = PunchOpponents.Ladder();
            if (_match.Result.Winner == 0)
                return CareerBeaten >= ladder.Count ? "CHAMPION OF THE WORLD!" : $"NEXT: {ladder[CareerBeaten].Name}";
            return $"SCOUT: {_opponent.Scouting.ToUpperInvariant()}";
        }
    }
}
