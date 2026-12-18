using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Punch;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// Punch! betting on a live fight (phase 11). Watchers (never the two coaches) bet with chips the server holds per
    /// account. The server prices on a background task so the fight never waits: 400 sims before the first bell, 200
    /// from the fight's state in each break. About 30 s into each round the bookie asks one flash question (100 sims, 10 s
    /// to lock in), settled at the bell. Bets settle at the fight's end. Pricing only ever plays copies: the fight's own
    /// state and its RNG are never touched. The coaches get none of these messages.
    /// </summary>
    public sealed partial class PunchRoom
    {
        public const int PreFightSims = 400, BreakSims = 200, FlashSims = 100, FlashLockSeconds = 10, FlashAskSeconds = 30;

        private FightSpec _spec;
        private PunchBoard _board;
        private FlashQuestion _flash;
        private int _flashRound;
        private bool _flashAsking;
        private FlashKind? _lastFlash;
        /// <summary>Each signed-in watcher's bets on this fight, by account id (kept after they leave: they still settle).</summary>
        private readonly Dictionary<string, PunchBook> _books = new Dictionary<string, PunchBook>();

        private bool IsWatcher(Connection c) => SeatOf(c.User?.Id) < 0;
        private IEnumerable<Connection> WatcherConnections() => _members.Where(IsWatcher).ToList();

        /// <summary>Room for one more spectator? Coaches (and anyone already in) always are; watchers are capped at 12.</summary>
        public bool HasRoomFor(Connection c)
        {
            lock (_lock)
            {
                if (_members.Contains(c)) return true;
                if (c.User != null && SeatOf(c.User.Id) >= 0) return true;
                return WatcherCount() < PunchRoomRules.MaxWatchers;
            }
        }

        /// <summary>The fight's deterministic salt for a pricing: from its seed and the round.</summary>
        private int Salt(int round) => unchecked(_start.Seed * 31 + round * 1009 + 17);

        /// <summary>The round the book is open for: 0 before the first bell, r in the break after round r, else -1.</summary>
        private int BookRound => _phase == PunchRoomPhase.PreFight ? 0 : _phase == PunchRoomPhase.Break ? _match.Round : -1;

        // ------------------------------------------------------------------ the fight's book

        /// <summary>Under the lock, as a fight starts: a fresh book, and the pre-fight prices on their way.</summary>
        private void OpenBook()
        {
            _spec = new FightSpec
            {
                Config = _match.Config, Seed = _start.Seed, Title = _start.Title, Names = (string[])_start.Names.Clone(),
                Styles = new[] { PunchOpponents.ById(_start.Styles[0]), PunchOpponents.ById(_start.Styles[1]) },
                Ref = PunchReferee.KindFor(_start.Seed), Cpu = new[] { _cpu[0] != null, _cpu[1] != null },
            };
            _books.Clear();
            _board = null; _flash = null; _flashRound = 0; _flashAsking = false; _lastFlash = null;
            foreach (Connection c in WatcherConnections()) if (c.User != null) SendBook(c, "", false, 0);
            Reprice(null, 0, PreFightSims);
        }

        /// <summary>Prices the fight off the room's thread; the board goes out if the book is still open for that round.</summary>
        private void Reprice(byte[] state, int round, int sims)
        {
            int id = _fightId, salt = Salt(round);
            FightSpec spec = _spec;
            _ = Task.Run(() =>
            {
                PunchBoard b;
                try
                {
                    PunchMatch shape = spec.Build();
                    if (state != null) using (var r = new BinaryReader(new MemoryStream(state))) shape.ReadState(r);
                    b = PunchOdds.Price(spec, state, sims, salt, shape);
                }
                catch (Exception e) { _log.LogWarning(e, "Room {Id}: Punch! pricing failed", Id); return; }
                lock (_lock)
                {
                    if (Stale(id) || BookRound != round) return;
                    _board = b;
                    byte[] msg = PunchBetCodec.Board(b);
                    foreach (Connection c in WatcherConnections()) c.Send(msg);
                }
            });
        }

        private PunchBook BookOf(string userId)
        {
            if (!_books.TryGetValue(userId, out PunchBook b)) _books[userId] = b = new PunchBook();
            return b;
        }

        private void SendBook(Connection c, string note, bool refused, long paid)
        {
            string uid = c.User?.Id;
            if (uid == null) return;
            var info = new PunchBookInfo { Note = note ?? "", Refused = refused, Paid = paid, Wallet = _lobby.Wallets.With(uid, w => w.Save()) };
            if (_books.TryGetValue(uid, out PunchBook b)) info.Bets = b.Bets.ToList();
            c.Send(PunchBetCodec.Book(info));
        }

        private static string Chips(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ bets and answers

        public string Bet(Connection c, BetMarket market, int option, long stake)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (uid == null) return "sign in to bet";
                if (SeatOf(uid) >= 0) return "no bets on your own fight";
                if (_state != 1 || _match == null) return "there's no fight to bet on right now";
                string why = null;
                PunchBet bet = null;
                if (_phase != PunchRoomPhase.PreFight && _phase != PunchRoomPhase.Break) why = "BETS CLOSE AT THE BELL";
                else
                {
                    PunchBook book = BookOf(uid);
                    bet = _lobby.Wallets.With(uid, w => book.Place(w, _match, _board, market, option, stake, out why));
                }
                if (bet == null) SendBook(c, "REFUSED: " + (why ?? "NO BET"), true, 0);
                else SendBook(c, $"ON: {Chips(bet.Stake)} ON {bet.Label} AT {bet.Odds:0.00}", false, 0);
                return null;
            }
        }

        public string AnswerFlash(Connection c, int round, int option)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (uid == null) return "sign in to answer the bookie";
                if (SeatOf(uid) >= 0) return "no bets on your own fight";
                string why = null;
                FlashQuestion mine = null;
                if (_flash == null || _flash.Round != round || _match == null || _match.Round != round || _phase != PunchRoomPhase.Fighting) why = "THAT QUESTION'S GONE";
                else if (_match.Tick >= _flash.LockTick) why = "TOO LATE: ANSWERS ARE LOCKED";
                else
                {
                    PunchBook book = BookOf(uid);
                    mine = book.Flashes.FirstOrDefault(q => q.Round == round);
                    if (mine == null) { mine = PunchBetCodec.Copy(_flash); mine.Answer = -1; book.Flashes.Add(mine); }
                    if (!book.AnswerFlash(_match, mine, option)) why = mine.Answer >= 0 ? "YOU'VE ANSWERED ALREADY" : "NO SUCH ANSWER";
                }
                if (why != null) { SendBook(c, "REFUSED: " + why, true, 0); return null; }
                c.Send(PunchBetCodec.Flash(mine));
                SendBook(c, "LOCKED IN: " + mine.Options[option], false, 0);
                return null;
            }
        }

        // ------------------------------------------------------------------ the bookie

        /// <summary>Under the lock, every pass of the round: about 30 s in, the round's question is worked out off-thread.</summary>
        private void MaybeAskFlash()
        {
            if (_spec == null || _flashAsking || _flashRound == _match.Round || _match.IsOver) return;
            if (_match.RoundTick < FlashAskSeconds * _match.Config.TickRate) return;
            _flashRound = _match.Round;
            _flashAsking = true;
            byte[] state = PunchOdds.Snapshot(_match);
            int id = _fightId, round = _match.Round, salt = Salt(round);
            FlashKind? avoid = _lastFlash;
            FightSpec spec = _spec;
            _ = Task.Run(() =>
            {
                FlashQuestion q = null;
                try
                {
                    PunchMatch copy = spec.Build();
                    using (var r = new BinaryReader(new MemoryStream(state))) copy.ReadState(r);
                    q = PunchOdds.PickFlash(spec, copy, FlashSims, FlashLockSeconds, avoid, salt);
                }
                catch (Exception e) { _log.LogWarning(e, "Room {Id}: Punch! flash question failed", Id); }
                lock (_lock)
                {
                    _flashAsking = false;
                    if (q == null || Stale(id) || _match.Round != round || _phase != PunchRoomPhase.Fighting) return;
                    // The fight moved on while it was worked out: give watchers at least half the lock time from now.
                    // Answers always count from LockTick, so a later lock never asks a settled question.
                    int rate = _match.Config.TickRate;
                    q.LockTick = Math.Max(q.LockTick, _match.Tick + FlashLockSeconds * rate / 2);
                    int bell = _match.Tick + (_match.Config.RoundTicks - _match.RoundTick);
                    if (bell - q.LockTick < 5 * rate) return;
                    _flash = q;
                    _lastFlash = q.Kind;
                    byte[] msg = PunchBetCodec.Flash(q);
                    foreach (Connection c in WatcherConnections()) c.Send(msg);
                }
            });
        }

        // ------------------------------------------------------------------ settling

        /// <summary>Under the lock, at the bell that ends a round: the flash question settles, and the break's prices start.</summary>
        private void RoundOver()
        {
            if (_spec == null) return;
            SettleNow(false);
            _board = null; // the old prices are stale now: none until the break's are worked out
            Reprice(PunchOdds.Snapshot(_match), _match.Round, BreakSims);
        }

        /// <summary>Under the lock, when the fight ends: everything settles.</summary>
        private void SettleFight()
        {
            if (_spec == null) return;
            SettleNow(true);
        }

        private void SettleNow(bool end)
        {
            var paid = new Dictionary<string, long>();
            var flashNews = new Dictionary<string, string>();
            foreach (KeyValuePair<string, PunchBook> kv in _books)
            {
                PunchBook book = kv.Value;
                var before = book.Flashes.Where(q => !q.Settled).ToList();
                paid[kv.Key] = _lobby.Wallets.With(kv.Key, w => book.Settle(w, _match));
                foreach (FlashQuestion q in before)
                    if (q.Settled && q.Answer >= 0)
                        flashNews[kv.Key] = q.Answer == q.Result ? $"FLASH: RIGHT! +{Chips(q.Pays[q.Answer])} CHIPS" : "FLASH: NOT THIS TIME";
            }
            if (end) VoidOpenBets(); // only bets with no result to settle by
            // The room's question, settled, to every watcher (with their own answer on it).
            FlashQuestion settled = null;
            if (_flash != null && !_flash.Settled && (end || _match.Phase != PunchPhase.Fighting || _match.Round != _flash.Round))
            {
                _flash.Result = PunchOdds.FlashOutcome(_flash.Kind, _flash.Fighter, _flash.Round, _flash.LockTick, _match.Events);
                settled = _flash;
                _flash = null;
            }
            foreach (Connection c in WatcherConnections())
            {
                string uid = c.User?.Id;
                if (settled != null)
                {
                    FlashQuestion q = uid != null && _books.TryGetValue(uid, out PunchBook b) ? b.Flashes.FirstOrDefault(x => x.Round == settled.Round) : null;
                    c.Send(PunchBetCodec.Flash(q ?? settled));
                }
                if (uid == null) continue;
                paid.TryGetValue(uid, out long p);
                flashNews.TryGetValue(uid, out string news);
                string note = news ?? "";
                if (end && _books.TryGetValue(uid, out PunchBook mine) && mine.Bets.Count > 0)
                {
                    long back = mine.Bets.Sum(x => x.Payout), staked = mine.Bets.Sum(x => x.Stake);
                    note = back > staked ? $"YOU'RE UP {Chips(back - staked)} CHIPS" : back == staked ? "YOU BROKE EVEN" : $"YOU'RE DOWN {Chips(staked - back)} CHIPS";
                }
                SendBook(c, note, false, p);
            }
        }

        /// <summary>Bets that can't be settled (the room closed, or the fight had no result) go back to their punters.</summary>
        private void VoidOpenBets()
        {
            foreach (KeyValuePair<string, PunchBook> kv in _books)
            {
                if (!kv.Value.Bets.Any(b => b.Status == BetStatus.Open)) continue;
                _lobby.Wallets.With(kv.Key, w =>
                {
                    foreach (PunchBet b in kv.Value.Bets.Where(x => x.Status == BetStatus.Open))
                    {
                        b.Status = BetStatus.Void; b.Payout = b.Stake;
                        w.Chips += b.Stake; w.Returned += b.Stake;
                    }
                    return 0;
                });
            }
        }

        // ------------------------------------------------------------------ joining and leaving

        /// <summary>Under the lock, after someone joins: a watcher gets the board, the open question and their book; everyone the listener count.</summary>
        private void Joined(Connection c)
        {
            c.Send(PunchBetCodec.Listeners(ListenerCount()));
            if (!IsWatcher(c)) return;
            if (_state == 1 && _board != null) c.Send(PunchBetCodec.Board(_board));
            if (_state == 1 && _flash != null)
            {
                FlashQuestion q = c.User != null && _books.TryGetValue(c.User.Id, out PunchBook b) ? b.Flashes.FirstOrDefault(x => x.Round == _flash.Round) : null;
                c.Send(PunchBetCodec.Flash(q ?? _flash));
            }
            if (c.User != null) SendBook(c, "", false, 0);
        }
    }
}
