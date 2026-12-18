using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Coachbots.Punch
{
    /// <summary>
    /// The betting desk for a fight on this machine (the AI card, phase 11). Prices are worked out off the main thread from
    /// snapshots taken on it (the fight is never read from another thread); the book settles as the fight goes, and the
    /// wallet is saved whenever chips move.
    /// </summary>
    public sealed class PunchLocalDesk : IPunchBetDesk
    {
        public const int PreFightSims = 400, BreakSims = 200, FlashSims = 100, FlashAtSeconds = 30, FlashLockSeconds = 10;

        private readonly FightSpec _spec;
        private readonly PunchMatch _m;
        private readonly PunchBook _book = new PunchBook();
        private readonly Action<PunchWallet> _save;
        private readonly List<FlashQuestion> _past = new List<FlashQuestion>();
        private PunchBoard _board;
        private Task<PunchBoard> _pricing;
        private int _pricedAfter = -1;
        private Task<FlashQuestion> _flashTask;
        private int _flashRound;
        private FlashKind? _lastKind;
        private FlashQuestion _flash;
        private int _settledFlashes;
        private bool _settledFight;

        public PunchWallet Wallet { get; }
        public PunchBoard Board => _board;
        public FlashQuestion Flash => _flash;
        public IReadOnlyList<FlashQuestion> PastFlashes => _past;
        public IReadOnlyList<PunchBet> Bets => _book.Bets;
        public long Chips => Wallet.Chips;
        public bool CanBet => _board != null && PunchBook.Open(_m);
        /// <summary>True while the prices are being worked out.</summary>
        public bool Pricing => _pricing != null;
        /// <summary>Chips paid by the latest settling (for the "+120" flourish), and when (frame-independent count).</summary>
        public long LastPaid { get; private set; }
        public int Payouts { get; private set; }
        /// <summary>Raised on the main thread when the bookie has a new question (for his voice).</summary>
        public event Action<FlashQuestion> Asked;
        /// <summary>True if the wallet was topped up when the desk opened.</summary>
        public bool ToppedUp { get; }

        public PunchLocalDesk(FightSpec spec, PunchMatch live, PunchWallet wallet, Action<PunchWallet> save, string today)
        {
            _spec = spec; _m = live; Wallet = wallet ?? new PunchWallet(); _save = save;
            ToppedUp = Wallet.TopUp(today);
            if (ToppedUp) _save?.Invoke(Wallet);
            byte[] start = PunchOdds.Snapshot(live);
            PunchMatch shape = Copy(start);
            int salt = spec.Seed;
            _pricing = Task.Run(() => PunchOdds.Price(_spec, start, PreFightSims, salt, shape));
            _pricedAfter = 0;
        }

        private PunchMatch Copy(byte[] state) => PunchOdds.Play(_spec, state, 0, _ => true);

        /// <summary>Once a frame, on the main thread.</summary>
        public void Update()
        {
            if (_pricing != null && _pricing.IsCompleted)
            {
                if (_pricing.Status == TaskStatus.RanToCompletion) _board = _pricing.Result;
                _pricing = null;
            }
            if (_flashTask != null && _flashTask.IsCompleted)
            {
                FlashQuestion q = _flashTask.Status == TaskStatus.RanToCompletion ? _flashTask.Result : null;
                _flashTask = null;
                // Too late (the round moved on, or there's no time left to answer): the bookie keeps quiet.
                if (q != null && _m.Phase == PunchPhase.Fighting && _m.Round == q.Round && _m.Tick < q.LockTick - 3 * _m.Config.TickRate)
                {
                    _flash = q; _lastKind = q.Kind;
                    _book.Flashes.Add(q);
                    Asked?.Invoke(q);
                }
            }

            // A fresh book in every break, from where the fight stands.
            if (!_m.IsOver && _m.Phase == PunchPhase.BetweenRounds && _pricedAfter != _m.Round && _pricing == null)
            {
                _board = null;
                _pricedAfter = _m.Round;
                byte[] state = PunchOdds.Snapshot(_m);
                PunchMatch shape = Copy(state);
                int salt = _spec.Seed * 31 + _m.Round;
                _pricing = Task.Run(() => PunchOdds.Price(_spec, state, BreakSims, salt, shape));
            }

            // The bookie's question, 30 s into each round.
            if (!_m.IsOver && _m.Phase == PunchPhase.Fighting && _flashRound != _m.Round && _flashTask == null
                && _m.RoundTick >= FlashAtSeconds * _m.Config.TickRate)
            {
                _flashRound = _m.Round;
                PunchMatch copy = Copy(PunchOdds.Snapshot(_m));
                FlashKind? avoid = _lastKind;
                int salt = _spec.Seed ^ (_m.Round * 9973);
                _flashTask = Task.Run(() => PunchOdds.PickFlash(_spec, copy, FlashSims, FlashLockSeconds, avoid, salt));
            }

            // Settling: flash questions at each bell, everything at the end.
            long paid = _book.Settle(Wallet, _m);
            int settled = 0;
            foreach (FlashQuestion q in _book.Flashes) if (q.Settled) settled++;
            bool fightNow = _m.IsOver && !_settledFight;
            if (fightNow) _settledFight = true;
            if (settled != _settledFlashes || paid > 0 || fightNow)
            {
                _settledFlashes = settled;
                if (_flash != null && _flash.Settled) { _past.Add(_flash); _flash = null; }
                if (paid > 0) { LastPaid = paid; Payouts++; }
                _save?.Invoke(Wallet);
            }
        }

        public string Place(BetMarket market, int option, long stake)
        {
            PunchBet b = _book.Place(Wallet, _m, _board, market, option, stake, out string why);
            if (b != null) _save?.Invoke(Wallet);
            return why;
        }

        public bool Answer(int option) => _flash != null && _book.AnswerFlash(_m, _flash, option);
    }
}
