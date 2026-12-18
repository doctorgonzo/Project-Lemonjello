using System;
using System.Collections.Generic;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Spectator mode (phase 11): a rolling card of computer corners fighting each other, and a book on every fight with
    /// play-money chips. Bets go on before the first bell and in the breaks at simulated prices; during each round the
    /// bookie asks a flash question (a free answer, a bonus if right). Everything is clickable; 1-3 answer the bookie.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const string WalletKey = "punch.wallet";
        private const int CardSize = 5;
        private const float SpectatorBookSeconds = 45f;

        /// <summary>An unanswered flash question still open: the fight runs at normal speed so it can be answered.</summary>
        private bool FlashWaiting => Desk?.Flash != null && Desk.Flash.Answer < 0 && _match.Tick < Desk.Flash.LockTick;
        private static readonly long[] Stakes = { 10, 50, 100, 250, 1000 };

        private bool _spectating;
        /// <summary>The book is on screen: spectating the AI card, or watching an online fight (the server's book).</summary>
        private bool Betting => _spectating || (Online && _watching && _online?.Desk != null);
        private IPunchBetDesk Desk => _spectating ? _desk : Online && _watching ? _online?.Desk : null;
        private readonly List<(PunchStyle red, PunchStyle blue, bool title)> _card = new List<(PunchStyle, PunchStyle, bool)>();
        private int _cardIndex;
        private PunchCpuCorner _cpu0;
        private CornerLine _firstBark0;
        private string _redBark = "";
        private float _redBarkUntil;
        private AudioSource _redOut, _bookieOut;
        private IPunchBetDesk _desk;
        private PunchLocalDesk _localDesk;
        private long _stake = 50;
        private string _bookieLine = "";
        private float _bookieUntil;
        private int _payoutsSeen;
        private float _paidFlashUntil;
        private long _paidFlash;
        private FlashQuestion _shownFlash;

        /// <summary>The bookie's name (designer, 2026-12-17).</summary>
        private const string BookieName = "THE BOOKIE";

        private static PunchWallet LoadWallet() => PunchWallet.Load(PlayerPrefs.GetString(WalletKey, ""));

        private static void SaveWallet(PunchWallet w)
        {
            PlayerPrefs.SetString(WalletKey, w.Save());
            PlayerPrefs.Save();
        }

        // ------------------------------------------------------------ the card

        /// <summary>A fresh card of five: the ladder's fighters and the ordinary rival, paired off, the last one the main event (5 rounds).</summary>
        private void NewCard()
        {
            _card.Clear();
            var pool = new List<PunchStyle> { PunchStyle.Standard };
            pool.AddRange(PunchOpponents.Ladder());
            var rng = new System.Random(_rng.Next());
            for (int i = 0; i < CardSize; i++)
            {
                PunchStyle a = pool[rng.Next(pool.Count)], b;
                do b = pool[rng.Next(pool.Count)]; while (b.Id == a.Id || (a.Mirror && b.Mirror));
                _card.Add((a, b, i == CardSize - 1));
            }
            _cardIndex = 0;
        }

        private void OpenSpectator()
        {
            NewCard();
            _spectating = true;
            _career = false;
            _screen = Screen.Fight;
            NewSpectatorFight();
        }

        private void NextOnCard()
        {
            _cardIndex++;
            if (_cardIndex >= _card.Count) { NewCard(); Note("A NEW CARD"); }
            NewSpectatorFight();
        }

        private void NewSpectatorFight()
        {
            (PunchStyle red, PunchStyle blue, bool title) = _card[_cardIndex];
            _seed = _rng.Next(1, int.MaxValue);
            _title = title;
            _opponent = blue;
            _me = 0; _scene.Player = 0;
            RefKind referee = PunchReferee.KindFor(_seed);
            _match = new PunchMatch(new PunchConfig(), _seed, new PunchOrders(), new PunchOrders(), title, red.Name, blue.Name, red, blue, referee);
            _cpu0 = new PunchCpuCorner(0, red, _seed + 1);
            _cpu = new PunchCpuCorner(1, blue, _seed);
            _match.GiveOrders(0, _cpu0.PlanFor(_match, 1, out _firstBark0), out _);
            _match.GiveOrders(1, _cpu.PlanFor(_match, 1, out _firstBark), out _);
            _plan = 0; _heard = null; _rivalBark = ""; _redBark = ""; _endHandled = false; _preFightLeft = 0f; _breakSkipped = false;
            _rigs = new[] { new WireRig(0), new WireRig(1) };
            _scene.People = new WireCrowd(_seed, LastName(red.Name), LastName(blue.Name));
            ResetCrowdSound(); _scene.CrowdShot = 0f;
            _commentary = new PunchCommentary(_seed);
            _commentaryUntil = 0f; _showReport = false; _reportRows = null;
            _inCorner = false; _scene.Corner = false; _cornerNote = null; _talk.Clear(); _shown.Clear(); _sayQueue.Clear();
            _accumulator = 0f; _eventsSeen = 0; _excitement = 0.2f; _breakLeft = _match.Config.BreakSeconds; _introLeft = IntroSeconds; _cardFlash = 0f; _roundBanner = 0f;

            var spec = new FightSpec { Config = _match.Config, Seed = _seed, Title = title, Names = new[] { red.Name, blue.Name }, Styles = new[] { red, blue }, Ref = referee, Cpu = new[] { true, true } };
            _localDesk = new PunchLocalDesk(spec, _match, LoadWallet(), SaveWallet, DateTime.Now.ToString("yyyy-MM-dd"));
            _localDesk.Asked += BookieAsks;
            _desk = _localDesk;
            _payoutsSeen = 0; _shownFlash = null; _paidFlashUntil = 0f;
            if (_localDesk.ToppedUp) Note($"BROKE? THE HOUSE SPOTS YOU {PunchWallet.TopUpTo} CHIPS FOR TODAY");
            BookieSays("Book's open. Get your money down.", "B UH1 K S _ OW1 P AH N _ _ G EH T _ Y ER _ M AH1 N IY _ D AW1 N");
        }

        /// <summary>Leaving spectator mode (back to the menu).</summary>
        private void CloseSpectator()
        {
            _spectating = false;
            _desk = null; _localDesk = null; _cpu0 = null;
        }

        // ------------------------------------------------------------ both corners (computer)

        private void SetUpSpectatorAudio()
        {
            _redOut = gameObject.AddComponent<AudioSource>();
            _redOut.playOnAwake = false; _redOut.volume = 0.55f; _redOut.panStereo = -0.45f;
            _bookieOut = gameObject.AddComponent<AudioSource>();
            _bookieOut.playOnAwake = false; _bookieOut.volume = 0.7f;
        }

        private void RedBark(CornerLine bark)
        {
            if (string.IsNullOrEmpty(bark.Text)) return;
            _redBark = bark.Text.ToUpperInvariant();
            _redBarkUntil = Time.unscaledTime + 3.5f;
            Play(_redOut, bark.Phonemes, bark.Text.GetHashCode(), 118f, 1.3f, "punch-red");
        }

        private void RedCornerTick()
        {
            if (_cpu0 != null && _cpu0.During(_match, out CornerLine bark) != null) RedBark(bark);
        }

        private void RedNextRound()
        {
            if (_cpu0 == null) return;
            PunchOrders plan = _cpu0.PlanFor(_match, _match.Round + 1, out CornerLine bark);
            _match.GiveOrders(0, plan, out _);
            RedBark(bark);
        }

        private void Play(AudioSource src, string phonemes, int seed, float pitch, float speed, string name)
        {
            if (src == null) return;
            string ph = Speech.Clean(phonemes);
            if (ph == null) return;
            float[] crunched = Grunge(Speech.Say(ph, false, seed, pitch, speed), seed);
            AudioClip clip = AudioClip.Create(name, crunched.Length, 1, Speech.Rate, false);
            clip.SetData(crunched, 0);
            if (src.clip != null && src.clip.name == name) Destroy(src.clip);
            src.clip = clip;
            src.volume = (name == "punch-bookie" ? 0.7f : 0.55f) * _soundVolume;
            src.Play();
        }

        // ------------------------------------------------------------ the bookie

        private void BookieSays(string text, string phonemes)
        {
            _bookieLine = text.ToUpperInvariant();
            _bookieUntil = Time.unscaledTime + 4f;
            Play(_bookieOut, phonemes, text.GetHashCode(), 92f, 1.45f, "punch-bookie");
        }

        private static string FlashPhonemes(FlashKind k) => k switch
        {
            FlashKind.MoreHooks => "HH UW1 _ L AE1 N D Z _ M AO1 R _ HH UH1 K S",
            FlashKind.MoreBody => "HH UW1 _ L AE1 N D Z _ M AO1 R _ T UW _ DH AH _ B AA1 D IY",
            FlashKind.MoreJabs => "HH UW1 _ L AE1 N D Z _ M AO1 R _ JH AE1 B Z",
            FlashKind.Knockdown => "EH1 N IY B AA D IY _ G OW1 IH NG _ D AW1 N",
            FlashKind.NextHaymaker => "HH UW1 _ L AE1 N D Z _ DH AH _ N EH1 K S T _ B AA1 M",
            FlashKind.RefWarns => "D AH Z _ DH AH _ R EH1 F _ W AO1 R N _ EH1 N IY B AA D IY",
            _ => "T EH1 N _ M AO1 R _ B IH F AO1 R _ DH AH _ B EH1 L",
        };

        private void BookieAsks(FlashQuestion q)
        {
            _bookieLine = "FLASH BET!";
            _bookieUntil = Time.unscaledTime + 2f;
            Play(_bookieOut, "F L AE1 SH _ B EH1 T _ _ " + FlashPhonemes(q.Kind), (int)q.Kind * 977 + q.Round, 92f, 1.45f, "punch-bookie");
        }

        // ------------------------------------------------------------ frame

        /// <summary>Every frame in spectator mode: the desk works, payouts are announced, keys answer the bookie.</summary>
        private void UpdateSpectator()
        {
            if (!Betting || Desk == null) return;
            _localDesk?.Update();
            if (_localDesk != null && _localDesk.Payouts != _payoutsSeen)
            {
                _payoutsSeen = _localDesk.Payouts;
                _paidFlash = _localDesk.LastPaid;
                _paidFlashUntil = Time.unscaledTime + 3f;
                if (_bookieOut != null) BookieSays("Pay the man.", "P EY1 _ DH AH _ M AE1 N");
            }
            // The bell takes the book down.
            Keyboard k = Keyboard.current;
            if (k != null && Desk.Flash != null)
            {
                if (k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame) AnswerFlash(0);
                if (k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame) AnswerFlash(1);
                if (k.digit3Key.wasPressedThisFrame || k.numpad3Key.wasPressedThisFrame) AnswerFlash(2);
            }
        }

        private void AnswerFlash(int option)
        {
            FlashQuestion q = Desk?.Flash;
            if (q == null || option >= q.Options.Length) return;
            if (Desk.Answer(option)) Note($"LOCKED IN: {q.Options[option]}");
            else Note(_match.Tick >= q.LockTick ? "TOO LATE: ANSWERS ARE LOCKED" : "ALREADY ANSWERED");
        }

        private void PlaceBet(BetMarket market, int option)
        {
            string why = Desk.Place(market, option, Math.Min(_stake, Desk.Chips));
            if (why != null) Note(why);
            else Note($"BET ON: {Desk.Board.Labels[(int)market][option]}  ·  {Math.Min(_stake, Desk.Chips)} AT {Desk.Board.Odds[(int)market][option]:0.00}");
        }

        // ------------------------------------------------------------ drawing

        /// <summary>The spectator's HUD, in place of the coach's orders card, talk button and corner.</summary>
        private void DrawSpectatorHud()
        {
            if (Desk == null) return;
            if (!_match.IsOver && (Desk.CanBet || (_localDesk != null && _localDesk.Pricing && (PreFight || _match.Phase == PunchPhase.BetweenRounds)) || PreFight))
                DrawBoard();
            else DrawSlip();
            DrawFlash();
            DrawBookie();
            DrawRedBark();
            if (Time.unscaledTime < _paidFlashUntil)
                _canvas.Text($"+{_paidFlash} CHIPS", new Vector2(0f, 150f), 30f, NeonPalette.Amber, TextAlign.Center, 1f);
        }

        private void DrawRedBark()
        {
            if (string.IsNullOrEmpty(_redBark) || _match.IsOver) return;
            float left = _redBarkUntil - Time.unscaledTime;
            if (left <= 0f) return;
            float a = Mathf.Clamp01(left / 0.5f);
            Vector2 at = new Vector2(-HalfW + 330f, 250f);
            _canvas.Text("RED CORNER", at + new Vector2(0f, 24f), 9f, NeonPalette.WithAlpha(NeonPalette.TextDim, a), TextAlign.Center, 0f);
            _canvas.Text("\"" + _redBark + "\"", at, 15f, NeonPalette.WithAlpha(NeonPalette.Teams[0], a), TextAlign.Center, 0.6f * a);
        }

        private void DrawChips(Vector2 at, TextAlign align)
        {
            _canvas.Text($"CHIPS {Desk.Chips:N0}", at, 16f, NeonPalette.Amber, align, 0.6f);
        }

        /// <summary>The board: three markets at the simulated prices, a stake, click a price to bet.</summary>
        private void DrawBoard()
        {
            float x0 = -HalfW + 40f, x1 = x0 + 500f, top = 330f;
            PunchBoard b = Desk.Board;
            // Height from the layout below: the header and stake (126), each market's title and gap (36), each option (34), the footer (34).
            float bottom = b == null ? top - 110f : top - 126f - 3 * 36f - (b.Odds[0].Length + b.Odds[1].Length + b.Odds[2].Length) * 34f - 34f;
            Panel(new Vector2(x0, bottom), new Vector2(x1, top));
            _canvas.Text(PreFight ? "THE BOOK  ·  BEFORE THE BELL" : $"THE BOOK  ·  AFTER ROUND {_match.Round}", new Vector2(x0 + 20f, top - 30f), 13f, NeonPalette.Amber, TextAlign.Left, 0.4f);
            DrawChips(new Vector2(x1 - 20f, top - 30f), TextAlign.Right);
            if (b == null)
            {
                _canvas.Text("THE BOOKIE IS MAKING THE BOOK...", new Vector2(x0 + 20f, top - 80f), 12f, NeonPalette.Text, TextAlign.Left, 0.2f);
                return;
            }

            // The stake.
            float sy = top - 74f;
            _canvas.Text("STAKE", new Vector2(x0 + 20f, sy), 10f, NeonPalette.TextDim, TextAlign.Left, 0f);
            float sx = x0 + 90f;
            foreach (long s in Stakes)
            {
                long st = s;
                bool can = Desk.Chips >= st;
                Button(new Rect(sx, sy - 14f, 66f, 30f), st >= 1000 ? "1K" : st.ToString(), NeonPalette.Bright, () => _stake = st, can, 11f, _stake == st);
                sx += 72f;
            }
            long all = Desk.Chips;
            Button(new Rect(sx, sy - 14f, 50f, 30f), "ALL", NeonPalette.Red, () => _stake = all, all > 0, 10f, _stake == all && all > 0);

            float y = sy - 52f;
            string[] titles = { "WHO WINS", "HOW IT ENDS", "WHEN IT ENDS" };
            for (int k = 0; k < 3; k++)
            {
                _canvas.Text(titles[k], new Vector2(x0 + 20f, y), 10f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                y -= 30f;
                for (int o = 0; o < b.Odds[k].Length; o++)
                {
                    int market = k, option = o;
                    bool gone = k == 2 && _match.Phase == PunchPhase.BetweenRounds && o < _match.Round;
                    Color c = k == 0 && o < 2 ? NeonPalette.Teams[o] : NeonPalette.Bright;
                    string label = $"{b.Labels[k][o]}";
                    Button(new Rect(x0 + 20f, y - 14f, 330f, 28f), label, c, () => PlaceBet((BetMarket)market, option), Desk.CanBet && !gone, 11f);
                    _canvas.Text(gone ? "-" : $"{b.Odds[k][o]:0.00}", new Vector2(x0 + 400f, y), 13f, gone ? NeonPalette.TextDim : NeonPalette.Amber, TextAlign.Center, 0.4f);
                    long mine = Backed((BetMarket)k, o);
                    _canvas.Text(mine > 0 ? $"ON {mine}" : gone ? "" : $"{b.Prob[k][o]:P0}", new Vector2(x1 - 20f, y), 9f, mine > 0 ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Right, mine > 0 ? 0.4f : 0f);
                    y -= 34f;
                }
                y -= 6f;
            }
            if (Desk.Bets.Count > 0) _canvas.Text($"{OpenBets()} BET{(OpenBets() == 1 ? "" : "S")} ON  ·  {Staked():N0} CHIPS RIDING", new Vector2(x0 + 20f, bottom + 18f), 10f, NeonPalette.Text, TextAlign.Left, 0.1f);
        }

        private long Backed(BetMarket market, int option) { long n = 0; foreach (PunchBet b in Desk.Bets) if (b.Market == market && b.Option == option && b.Status == BetStatus.Open) n += b.Stake; return n; }
        private int OpenBets() { int n = 0; foreach (PunchBet b in Desk.Bets) if (b.Status == BetStatus.Open) n++; return n; }
        private long Staked() { long n = 0; foreach (PunchBet b in Desk.Bets) if (b.Status == BetStatus.Open) n += b.Stake; return n; }

        /// <summary>During a round: the chips and the bets riding, bottom left.</summary>
        private void DrawSlip()
        {
            float x0 = -HalfW + 40f;
            int shown = 0;
            float y = -200f;
            DrawChips(new Vector2(x0, -170f), TextAlign.Left);
            for (int i = Desk.Bets.Count - 1; i >= 0 && shown < 5; i--, shown++)
            {
                PunchBet b = Desk.Bets[i];
                Color c = b.Status == BetStatus.Won ? NeonPalette.Amber : b.Status == BetStatus.Lost ? NeonPalette.TextDim : NeonPalette.Text;
                string tail = b.Status == BetStatus.Open ? $"{b.Stake} @ {b.Odds:0.00}" : b.Status == BetStatus.Won ? $"WON {b.Payout}" : b.Status == BetStatus.Void ? "VOID: STAKE BACK" : "LOST";
                _canvas.Text($"{b.Label}  ·  {tail}", new Vector2(x0, y), 10f, c, TextAlign.Left, 0.1f);
                y -= 20f;
            }
            if (Desk.Bets.Count == 0 && !_match.IsOver) _canvas.Text("NO BETS ON THIS ONE  ·  THE BOOK OPENS IN THE BREAK", new Vector2(x0, y), 10f, NeonPalette.TextDim, TextAlign.Left, 0f);
        }

        /// <summary>The bookie's question: answer buttons with the bonus each pays, the lock countdown, then the result.</summary>
        private void DrawFlash()
        {
            FlashQuestion q = Desk.Flash;
            if (q != null) _shownFlash = q;
            if (q == null)
            {
                // The last answer, for a few seconds after the bell.
                FlashQuestion last = _shownFlash;
                if (last == null || !last.Settled || last.Answer < 0 || !(_match.Phase == PunchPhase.BetweenRounds || _match.IsOver)) return;
                bool right = last.Answer == last.Result;
                _canvas.Text(right ? $"FLASH BET: RIGHT!  +{last.Pays[last.Answer]}" : $"FLASH BET: WRONG  ·  IT WAS {last.Options[last.Result]}",
                    new Vector2(0f, -250f), 14f, right ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Center, 0.5f);
                return;
            }
            float w = 760f, cx = 0f, top = -200f, h = 160f;
            Panel(new Vector2(cx - w * 0.5f, top - h), new Vector2(cx + w * 0.5f, top));
            int left = Mathf.Max(0, (q.LockTick - _match.Tick + _match.Config.TickRate - 1) / _match.Config.TickRate);
            bool locked = _match.Tick >= q.LockTick;
            _canvas.Text("FLASH BET", new Vector2(cx - w * 0.5f + 20f, top - 26f), 12f, NeonPalette.Red, TextAlign.Left, 0.6f);
            _canvas.Text(locked ? "LOCKED  ·  SETTLES AT THE BELL" : $"{left} S TO LOCK IN  ·  FREE", new Vector2(cx + w * 0.5f - 20f, top - 26f), 10f, locked ? NeonPalette.TextDim : NeonPalette.Amber, TextAlign.Right, 0.2f);
            _canvas.Text(q.Text, new Vector2(cx, top - 58f), 15f, NeonPalette.Bright, TextAlign.Center, 0.5f);
            int n = q.Options.Length;
            float bw = (w - 40f - (n - 1) * 12f) / n, bx = cx - w * 0.5f + 20f;
            for (int o = 0; o < n; o++)
            {
                int option = o;
                Color c = q.Options[o] == _match.Fighters[0].Name.ToUpperInvariant() ? NeonPalette.Teams[0] : q.Options[o] == _match.Fighters[1].Name.ToUpperInvariant() ? NeonPalette.Teams[1] : NeonPalette.Bright;
                bool picked = q.Answer == o;
                Button(new Rect(bx, top - 130f, bw, 44f), $"{o + 1}  {q.Options[o]}  ·  +{q.Pays[o]}", c, () => AnswerFlash(option), !locked && q.Answer < 0, 12f, picked);
                if (picked) _canvas.Text("YOUR PICK", new Vector2(bx + bw * 0.5f, top - 142f), 9f, NeonPalette.Amber, TextAlign.Center, 0.5f);
                bx += bw + 12f;
            }
        }

        /// <summary>The bookie at ringside: a little wire portrait (bowler hat, cigar) and what he just said.</summary>
        private void DrawBookie()
        {
            Vector2 at = new Vector2(HalfW - 120f, -220f);
            bool talking = Time.unscaledTime < _bookieUntil;
            Color c = NeonPalette.Amber;
            _canvas.Circle(at, 26f, 2f, c, 0.5f, 18);
            _canvas.FillRect(at + new Vector2(-24f, 22f), at + new Vector2(24f, 28f), NeonPalette.WithAlpha(c, 0.9f)); // hat brim
            _canvas.FillRect(at + new Vector2(-15f, 28f), at + new Vector2(15f, 48f), NeonPalette.WithAlpha(c, 0.9f)); // crown
            float mouth = talking ? 3f + 3f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 18f)) : 1.5f;
            _canvas.FillRect(at + new Vector2(-8f, -12f - mouth * 0.5f), at + new Vector2(8f, -12f + mouth * 0.5f), c);
            _canvas.FillRect(at + new Vector2(8f, -13f), at + new Vector2(30f, -9f), NeonPalette.WithAlpha(NeonPalette.Red, 0.9f)); // cigar
            _canvas.Text(BookieName, at + new Vector2(0f, -46f), 10f, c, TextAlign.Center, 0.3f);
            if (talking) _canvas.Text("\"" + _bookieLine + "\"", at + new Vector2(-40f, 0f), 12f, NeonPalette.Bright, TextAlign.Right, 0.3f);
        }

        /// <summary>The result screen's extra line: how the book went on this fight.</summary>
        private string BookResultLine()
        {
            if (Desk == null) return "";
            long staked = 0, back = 0;
            foreach (PunchBet b in Desk.Bets) { staked += b.Stake; back += b.Payout; }
            long flash = 0;
            foreach (FlashQuestion q in Desk.PastFlashes) if (q.Answer >= 0 && q.Answer == q.Result) flash += q.Pays[q.Answer];
            if (staked == 0 && flash == 0) return $"NO BETS ON THIS ONE  ·  CHIPS {Desk.Chips:N0}";
            long net = back - staked + flash;
            return $"STAKED {staked:N0}  ·  BACK {back:N0}  ·  FLASH +{flash}  ·  {(net >= 0 ? "UP" : "DOWN")} {Math.Abs(net):N0}  ·  CHIPS {Desk.Chips:N0}";
        }
    }
}
