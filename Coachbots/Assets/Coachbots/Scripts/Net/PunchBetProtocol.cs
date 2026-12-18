using System;
using System.Collections.Generic;
using System.IO;
using Coachbots.Punch;

namespace Coachbots.Net
{
    // Punch! online betting (phase 11, protocol 12). The server runs the real fight, so it prices, holds the chips and
    // settles; watchers send bets and flash answers, and get back the board, the bookie's questions and their own book.
    // The two coaches never get any of it (they can't bet on their own fight, and never see watchers' bets).

    public static class PunchRoomRules
    {
        /// <summary>Spectators (and bettors) one fight takes (designer, 2026-12-17). The coaches don't count.</summary>
        public const int MaxWatchers = 12;
        public static string Full => $"this fight's full of spectators ({MaxWatchers}): try another one";
    }

    /// <summary>One watcher's side of the book: their wallet, their bets on this fight, and what just happened.</summary>
    public sealed class PunchBookInfo
    {
        /// <summary>PunchWallet.Save() text (chips and record).</summary>
        public string Wallet = "";
        public List<PunchBet> Bets = new List<PunchBet>();
        /// <summary>What just happened, for the screen ("REFUSED: BETS CLOSE AT THE BELL", "+340 CHIPS"), or "".</summary>
        public string Note = "";
        /// <summary>Chips paid by the settling that sent this (0 otherwise).</summary>
        public long Paid;
        /// <summary>True when Note is a refusal.</summary>
        public bool Refused;
    }

    public static class PunchBetCodec
    {
        // ------------------------------------------------------------ client -> server

        public static byte[] Bet(BetMarket market, int option, long stake) => Codec.Build(MsgType.PunchBet, w => { w.Write((byte)market); w.Write(option); w.Write(stake); });
        public static (BetMarket market, int option, long stake) ReadBet(BinaryReader r) => ((BetMarket)Math.Min(r.ReadByte(), (byte)BetMarket.Flash), r.ReadInt32(), r.ReadInt64());

        public static byte[] FlashAnswer(int round, int option) => Codec.Build(MsgType.PunchFlashAnswer, w => { w.Write(round); w.Write(option); });
        public static (int round, int option) ReadFlashAnswer(BinaryReader r) => (r.ReadInt32(), r.ReadInt32());

        public static byte[] Listen(bool on) => Codec.Build(MsgType.PunchListen, w => w.Write(on));
        public static byte[] VoiceShare(bool on) => Codec.Build(MsgType.PunchVoiceShare, w => w.Write(on));

        // ------------------------------------------------------------ server -> client

        public static byte[] Board(PunchBoard b) => Codec.Build(MsgType.PunchBoard, w =>
        {
            w.Write(b.Round); w.Write(b.Sims);
            for (int k = 0; k < 3; k++)
            {
                int n = b.Odds[k]?.Length ?? 0;
                w.Write(n);
                for (int o = 0; o < n; o++)
                {
                    w.Write(b.Prob[k][o]); w.Write(b.Odds[k][o]);
                    Codec.WriteString(w, b.Labels[k]?[o] ?? "");
                    w.Write(b.Counts[k] != null && o < b.Counts[k].Length ? b.Counts[k][o] : 0);
                }
            }
        });

        public static PunchBoard ReadBoard(BinaryReader r)
        {
            var b = new PunchBoard { Round = r.ReadInt32(), Sims = r.ReadInt32() };
            for (int k = 0; k < 3; k++)
            {
                int n = r.ReadInt32();
                if (n < 0 || n > 32) throw new InvalidDataException("bad board");
                b.Prob[k] = new float[n]; b.Odds[k] = new float[n]; b.Labels[k] = new string[n]; b.Counts[k] = new int[n];
                for (int o = 0; o < n; o++)
                {
                    b.Prob[k][o] = r.ReadSingle(); b.Odds[k][o] = r.ReadSingle();
                    b.Labels[k][o] = Codec.ReadString(r, 64) ?? ""; b.Counts[k][o] = r.ReadInt32();
                }
            }
            return b;
        }

        public static byte[] Flash(FlashQuestion q) => Codec.Build(MsgType.PunchFlash, w =>
        {
            w.Write((byte)q.Kind); w.Write(q.Fighter); w.Write(q.Round); w.Write(q.PricedTick); w.Write(q.LockTick);
            Codec.WriteString(w, q.Text);
            w.Write(q.Options.Length);
            for (int o = 0; o < q.Options.Length; o++)
            {
                Codec.WriteString(w, q.Options[o]);
                w.Write(o < q.Prob.Length ? q.Prob[o] : 0f);
                w.Write(o < q.Pays.Length ? q.Pays[o] : 0L);
            }
            w.Write(q.Answer); w.Write(q.Result);
        });

        public static FlashQuestion ReadFlash(BinaryReader r)
        {
            var q = new FlashQuestion { Kind = (FlashKind)r.ReadByte(), Fighter = r.ReadInt32(), Round = r.ReadInt32(), PricedTick = r.ReadInt32(), LockTick = r.ReadInt32() };
            q.Text = Codec.ReadString(r, 200) ?? "";
            int n = r.ReadInt32();
            if (n < 0 || n > 8) throw new InvalidDataException("bad flash question");
            q.Options = new string[n]; q.Prob = new float[n]; q.Pays = new long[n];
            for (int o = 0; o < n; o++) { q.Options[o] = Codec.ReadString(r, 64) ?? ""; q.Prob[o] = r.ReadSingle(); q.Pays[o] = r.ReadInt64(); }
            q.Answer = r.ReadInt32(); q.Result = r.ReadInt32();
            return q;
        }

        /// <summary>A copy for one watcher (their own answer on it).</summary>
        public static FlashQuestion Copy(FlashQuestion q) => new FlashQuestion
        {
            Kind = q.Kind, Fighter = q.Fighter, Round = q.Round, PricedTick = q.PricedTick, LockTick = q.LockTick, Text = q.Text,
            Options = (string[])q.Options.Clone(), Prob = (float[])q.Prob.Clone(), Pays = (long[])q.Pays.Clone(), Answer = q.Answer, Result = q.Result,
        };

        public static byte[] Book(PunchBookInfo b) => Codec.Build(MsgType.PunchBook, w =>
        {
            Codec.WriteString(w, b.Wallet);
            w.Write(b.Bets.Count);
            foreach (PunchBet x in b.Bets)
            {
                w.Write((byte)x.Market); w.Write(x.Option); w.Write(x.Stake); w.Write(x.Odds); w.Write(x.PlacedRound);
                w.Write((byte)x.Status); w.Write(x.Payout); Codec.WriteString(w, x.Label);
            }
            Codec.WriteString(w, b.Note); w.Write(b.Paid); w.Write(b.Refused);
        });

        public static PunchBookInfo ReadBook(BinaryReader r)
        {
            var b = new PunchBookInfo { Wallet = Codec.ReadString(r, 2048) ?? "" };
            int n = r.ReadInt32();
            if (n < 0 || n > 500) throw new InvalidDataException("bad book");
            for (int i = 0; i < n; i++)
                b.Bets.Add(new PunchBet
                {
                    Market = (BetMarket)r.ReadByte(), Option = r.ReadInt32(), Stake = r.ReadInt64(), Odds = r.ReadSingle(), PlacedRound = r.ReadInt32(),
                    Status = (BetStatus)r.ReadByte(), Payout = r.ReadInt64(), Label = Codec.ReadString(r, 64) ?? "",
                });
            b.Note = Codec.ReadString(r, 200) ?? ""; b.Paid = r.ReadInt64(); b.Refused = r.ReadBoolean();
            return b;
        }

        public static byte[] Listeners(int n) => Codec.Build(MsgType.PunchListeners, w => w.Write(n));
    }

    /// <summary>
    /// The betting desk for a live online fight (the UI talks to it through IPunchBetDesk, as it does to the offline
    /// desk). A mirror of the server's book: the board, the bookie's question, this watcher's bets and chips. A bet goes
    /// on here at once (optimistically) and the server's PunchBook that follows is the truth, refusals included.
    /// </summary>
    public sealed class PunchOnlineDesk : IPunchBetDesk
    {
        private readonly Action<byte[]> _send;
        private readonly List<FlashQuestion> _past = new List<FlashQuestion>();
        private List<PunchBet> _bets = new List<PunchBet>();

        public PunchOnlineDesk(Action<byte[]> send) { _send = send; }

        /// <summary>The room's fight (its clock says when the book's open and when a question locks).</summary>
        public PunchMirror Mirror { get; set; }
        public bool SignedIn { get; set; }
        /// <summary>In a corner of this fight: no bets (and the server sends nothing to bet on).</summary>
        public bool Coach { get; set; }

        public PunchBoard Board { get; private set; }
        public FlashQuestion Flash { get; private set; }
        public IReadOnlyList<FlashQuestion> PastFlashes => _past;
        public IReadOnlyList<PunchBet> Bets => _bets;
        public PunchWallet Wallet { get; private set; } = new PunchWallet();
        public long Chips => Wallet.Chips;
        /// <summary>The server has sent this watcher's wallet (until then Chips is only the starting figure).</summary>
        public bool HasWallet { get; private set; }
        /// <summary>The newest news from the book ("+340 CHIPS", a refusal), and a count that goes up with each.</summary>
        public string Note { get; private set; } = "";
        public bool NoteRefused { get; private set; }
        public int NoteCount { get; private set; }
        public long LastPaid { get; private set; }

        private bool Stool => Mirror != null && (Mirror.Clock.Phase == PunchRoomPhase.PreFight || Mirror.Clock.Phase == PunchRoomPhase.Break);

        public bool CanBet => SignedIn && !Coach && Board != null && Mirror != null && !Mirror.Match.IsOver && Stool;

        /// <summary>A new fight in the room: its book starts empty (the wallet stays).</summary>
        public void Reset()
        {
            Board = null; Flash = null; _past.Clear(); _bets = new List<PunchBet>(); Note = ""; NoteRefused = false; LastPaid = 0;
        }

        public string Place(BetMarket market, int option, long stake)
        {
            if (!SignedIn) return "SIGN IN TO BET";
            if (Coach) return "NO BETS ON YOUR OWN FIGHT";
            if (Board == null) return "THE BOOK ISN'T OPEN YET";
            if (Mirror == null || Mirror.Match.IsOver || !Stool) return "BETS CLOSE AT THE BELL";
            if (market == BetMarket.Flash) return "ANSWER THE BOOKIE INSTEAD";
            if (stake < PunchWallet.MinBet) return $"MINIMUM BET {PunchWallet.MinBet}";
            if (stake > Wallet.Chips) return "NOT ENOUGH CHIPS";
            float[] odds = Board.Odds[(int)market];
            if (odds == null || option < 0 || option >= odds.Length) return "NO SUCH BET";
            int gone = Mirror.Clock.Phase == PunchRoomPhase.Break ? Mirror.Clock.Round : 0;
            if (market == BetMarket.Round && option < gone) return "THAT ROUND'S GONE";
            // On at once; the server's book replaces this (and says so if it refused).
            Wallet.Chips -= stake;
            _bets.Add(new PunchBet { Market = market, Option = option, Stake = stake, Odds = odds[option], PlacedRound = Mirror.Clock.Round, Label = Board.Labels[(int)market][option] });
            _send(PunchBetCodec.Bet(market, option, stake));
            return null;
        }

        public bool Answer(int option)
        {
            FlashQuestion q = Flash;
            if (q == null || q.Settled || q.Answer >= 0 || option < 0 || option >= q.Options.Length || SignedIn == false || Coach) return false;
            if (Mirror == null || Mirror.Clock.Round != q.Round || Mirror.Clock.Tick >= q.LockTick) return false;
            q.Answer = option;
            _send(PunchBetCodec.FlashAnswer(q.Round, option));
            return true;
        }

        /// <summary>A message from the server: true if it was the book's.</summary>
        public bool Take(MsgType type, BinaryReader body)
        {
            switch (type)
            {
                case MsgType.PunchBoard: Board = PunchBetCodec.ReadBoard(body); return true;
                case MsgType.PunchFlash:
                {
                    FlashQuestion q = PunchBetCodec.ReadFlash(body);
                    if (q.Settled)
                    {
                        if (Flash != null && Flash.Round == q.Round) Flash = null;
                        _past.RemoveAll(p => p.Round == q.Round);
                        _past.Add(q);
                    }
                    else Flash = q;
                    return true;
                }
                case MsgType.PunchBook:
                {
                    PunchBookInfo b = PunchBetCodec.ReadBook(body);
                    Wallet = PunchWallet.Load(b.Wallet);
                    HasWallet = true;
                    _bets = b.Bets;
                    if (b.Note.Length > 0) { Note = b.Note; NoteRefused = b.Refused; NoteCount++; }
                    if (b.Paid > 0) LastPaid = b.Paid;
                    return true;
                }
            }
            return false;
        }
    }
}
