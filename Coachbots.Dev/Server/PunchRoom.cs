using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Punch;
using Coachbots.Salvo;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// A Punch! room (phase 8): two corners, one fight, anyone watching. A seat is a coach; an empty seat is the
    /// computer's corner. The server plays the fight in real time and owns every decision: the coach's words come in as
    /// ordinary Order messages and are read here exactly as single-player reads them (the keyword reading at once, then
    /// the fighter's AI, op "punch" in a round and "punch-break" on the stool), under the same budget and hourly limits.
    /// Clients replay the fight from its seed and the plans as they go in (PunchMirror), and everyone hears both corners.
    /// </summary>
    public sealed partial class PunchRoom : IGameRoom
    {
        private const string NotHere = "this is a Punch! room";

        private sealed class Seat
        {
            public string UserId, Name = "";
            public bool Ready;
            public void Clear() { UserId = null; Name = ""; Ready = false; }
        }

        /// <summary>A human corner's side of the conversation (the server's copy of what single-player keeps).</summary>
        private sealed class Corner
        {
            public readonly List<CornerTurn> Talk = new List<CornerTurn>();
            public List<CornerLine> Report = new List<CornerLine>();
            public string Note;
            public int Request;
            public bool Thinking, Understood, Complained;
            public PunchReply KeywordReply;
            public PunchOrders Basis, Late;
        }

        private readonly object _lock = new object();
        private readonly List<Connection> _members = new List<Connection>();
        private readonly Seat[] _seats = { new Seat(), new Seat() };
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private readonly Random _rng = new Random();
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private RoomConfig _config;
        private string _hostUserId;
        private byte _state; // 0 waiting, 1 fighting
        private bool _closed;
        private int _lastWinner = -2;
        private string _lastReason = "", _lastWinnerName = "";

        // The fight. _fightId changes with each fight and when the room closes, so a stale loop or AI answer stops.
        private int _fightId, _requests;
        private PunchMatch _match;
        private PunchStartInfo _start;
        private PunchRoomPhase _phase = PunchRoomPhase.Waiting;
        private float _bellAt, _bellLatest;
        private readonly PunchCpuCorner[] _cpu = new PunchCpuCorner[2];
        private readonly Corner[] _corners = new Corner[2];
        private readonly PunchOrders[] _sent = new PunchOrders[2];
        private readonly List<byte[]> _history = new List<byte[]>(); // PunchStart and every plan so far, for whoever joins late
        private CornerLine[] _firstBarks = new CornerLine[2];

        public string Id { get; }

        public PunchRoom(string id, RoomConfig config, Lobby lobby, ILogger log)
        {
            Id = id; _config = config.Clone(); _lobby = lobby; _log = log;
        }

        private float Now => (float)_watch.Elapsed.TotalSeconds;
        private float Speed => Math.Max(1f, _config.Speed);

        // ------------------------------------------------------------------ views

        public RoomInfo Info()
        {
            lock (_lock)
                return new RoomInfo
                {
                    Id = Id, Name = DisplayName(), State = _state, Robots = 2, Humans = _seats.Count(s => s.UserId != null), Watchers = WatcherCount(),
                    Teams = false, Drones = 0, HostName = NameOf(_hostUserId), Mode = GameMode.Punch,
                };
        }

        public bool Closed { get { lock (_lock) return _closed; } }

        private string DisplayName() => string.IsNullOrWhiteSpace(_config.Name) ? $"{NameOf(_hostUserId)}'S FIGHT" : _config.Name;

        private string NameOf(string userId)
        {
            if (userId == null) return "";
            foreach (Connection c in _members) if (c.User?.Id == userId) return c.User.Name;
            foreach (Seat s in _seats) if (s.UserId == userId) return s.Name;
            return "";
        }

        private bool IsConnected(string userId) => userId != null && _members.Any(c => c.User?.Id == userId);
        private int SeatOf(string userId) => userId == null ? -1 : Array.FindIndex(_seats, s => s.UserId == userId);
        private int WatcherCount() => _members.Count(c => SeatOf(c.User?.Id) < 0);
        private string WhoIs(string uid) => $"{NameOf(uid)} ({uid})";

        private RoomStateInfo State() => new RoomStateInfo
        {
            Id = Id, Config = _config.Clone(), State = _state, HostUserId = _hostUserId, Watchers = WatcherCount(),
            Seats = _seats.Select(s => new SeatInfo { UserId = s.UserId, Name = s.Name, Ready = s.Ready, Connected = IsConnected(s.UserId) }).ToArray(),
            LastWinner = _lastWinner, LastReason = _lastReason, LastWinnerName = _lastWinnerName,
            Series = new SeriesInfo { BestOf = 1, Round = _match?.Round ?? 0, Wins = new int[2], RoundWinners = Array.Empty<int>(), Winner = -1 },
        };

        private void Changed()
        {
            byte[] msg = Codec.RoomState(State());
            foreach (Connection c in _members) c.Send(msg);
        }

        private void ToAll(byte[] msg)
        {
            foreach (Connection c in _members) c.Send(msg);
        }

        private void SendClock()
        {
            if (_match == null) return;
            ToAll(PunchCodec.Clock(new PunchClockInfo
            {
                Phase = _phase, Tick = _match.Tick, Round = _match.Round, Hash = _match.StateHash(), State = PunchCodec.StateOf(_match),
                SecondsLeft = _phase == PunchRoomPhase.PreFight || _phase == PunchRoomPhase.Break ? Math.Max(0f, (_bellAt - Now) * Speed) : 0f,
            }));
        }

        // ------------------------------------------------------------------ people

        public void Add(Connection c, int seat = -1)
        {
            lock (_lock)
            {
                if (!_members.Contains(c)) _members.Add(c);
                c.Room = this;
                if (_hostUserId == null && c.User != null) _hostUserId = c.User.Id;
                if (seat >= 0 && seat < 2 && c.User != null && _seats[seat].UserId == null && SeatOf(c.User.Id) < 0)
                {
                    _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name;
                }
                Changed();
                // Joining mid-fight: the fight and its plans so far, for the copy to catch up.
                if (_state == 1)
                {
                    foreach (byte[] m in _history) c.Send(m);
                    c.Send(PunchCodec.Clock(new PunchClockInfo { Phase = _phase, Tick = _match.Tick, Round = _match.Round, Hash = _match.StateHash(), State = PunchCodec.StateOf(_match) }));
                }
                Joined(c); // phase 11: the book and the listeners
            }
        }

        public void Remove(Connection c)
        {
            bool close;
            lock (_lock)
            {
                _members.Remove(c);
                if (c.Room == this) c.Room = null;
                Left(c);
                string uid = c.User?.Id;
                if (uid != null && !IsConnected(uid))
                {
                    // Waiting: their seat opens. Fighting: the fighter fights on with the last plan it was given.
                    int seat = SeatOf(uid);
                    if (seat >= 0 && _state == 0) _seats[seat].Clear();
                    if (_hostUserId == uid) PickNewHost();
                }
                close = _members.Count == 0;
                if (close) { VoidOpenBets(); _closed = true; _fightId++; }
                else Changed();
            }
            if (close) _lobby.Close(this);
        }

        private void PickNewHost()
        {
            _hostUserId = null;
            foreach (Seat s in _seats) if (IsConnected(s.UserId)) { _hostUserId = s.UserId; return; }
            foreach (Connection m in _members) if (m.User != null) { _hostUserId = m.User.Id; return; }
        }

        // ------------------------------------------------------------------ seats and settings

        public string TakeSeat(Connection c, int seat)
        {
            lock (_lock)
            {
                if (c.User == null) return "sign in to take a corner";
                if (_state != 0) return "corners are locked until the fight ends";
                if (seat < 0 || seat >= 2) return "no such corner";
                if (_seats[seat].UserId == c.User.Id) return null;
                if (_seats[seat].UserId != null) return "that corner is taken";
                int old = SeatOf(c.User.Id);
                if (old >= 0) _seats[old].Clear();
                _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name; _seats[seat].Ready = false;
                Changed();
                return null;
            }
        }

        public string LeaveSeat(Connection c)
        {
            lock (_lock)
            {
                if (_state != 0) return "corners are locked until the fight ends";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "you're not in a corner";
                _seats[seat].Clear();
                Changed();
                return null;
            }
        }

        public string PickBot(Connection c, string bot) => "in Punch! you are the corner: there's no bot to pick";

        /// <summary>READY before the fight (the host then starts), and on the stool: once every coach is, the bell rings.</summary>
        public string SetReady(Connection c, bool ready)
        {
            lock (_lock)
            {
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a corner first";
                if (_state == 1 && _phase != PunchRoomPhase.PreFight && _phase != PunchRoomPhase.Break) return "READY works before the fight and on the stool";
                _seats[seat].Ready = ready;
                Changed();
                return null;
            }
        }

        public string UpdateConfig(Connection c, RoomConfig config)
        {
            lock (_lock)
            {
                if (c.User == null || c.User.Id != _hostUserId) return "only the host can change the room";
                if (config.Mode != GameMode.Punch) return "the game is chosen when the room is made";
                if (_state != 0) return "wait for the fight to end";
                foreach (Seat s in _seats) s.Ready = false;
                _config = config.Clone();
                Changed();
                return null;
            }
        }

        public string Start(Connection c)
        {
            lock (_lock)
            {
                if (c.User == null || c.User.Id != _hostUserId) return "only the host can start";
                if (_state != 0) return "the fight already started";
                if (!_seats.Any(s => s.UserId != null)) return "take a corner first";
                if (_seats.Any(s => s.UserId != null && !s.Ready)) return "waiting for both corners to be ready";
                BeginFight();
                return null;
            }
        }

        public string VoteRematch(Connection c, bool yes) => "Punch! rooms go again with READY and START";

        // ------------------------------------------------------------------ the fight

        /// <summary>Under the lock: the fight from the corners as they are; the loop runs it.</summary>
        private void BeginFight()
        {
            int seed = _rng.Next(1, int.MaxValue);
            _start = new PunchStartInfo { Seed = seed, Title = _config.Title };
            for (int i = 0; i < 2; i++)
            {
                _start.Owners[i] = _seats[i].UserId;
                _start.Names[i] = _seats[i].UserId != null ? (_seats[i].Name ?? "").ToUpperInvariant() : "RIVAL";
                _start.Styles[i] = "standard";
            }
            if (_start.Names[0] == _start.Names[1]) { _start.Names[0] += " (RED)"; _start.Names[1] += " (BLUE)"; }
            _match = _start.Build();
            _history.Clear();
            _history.Add(PunchCodec.Start(_start));
            for (int i = 0; i < 2; i++)
            {
                _sent[i] = _match.Fighters[i].Orders;
                _corners[i] = _seats[i].UserId != null ? new Corner() : null;
                _cpu[i] = _seats[i].UserId == null ? new PunchCpuCorner(i, PunchStyle.Standard, seed + i) : null;
                _firstBarks[i] = default;
                if (_cpu[i] != null) _match.GiveOrders(i, _cpu[i].PlanFor(_match, 1, out _firstBarks[i]), out _);
            }
            foreach (Seat s in _seats) s.Ready = false;
            _state = 1;
            _phase = PunchRoomPhase.PreFight;
            OpenBell(_lobby.PunchPreFightSeconds);
            int id = ++_fightId;
            _log.LogInformation("Room {Id}: Punch! fight starts, {Rounds} rounds, {Red} v {Blue}", Id, _match.RoundsTotal, _start.Names[0], _start.Names[1]);
            Changed();
            ToAll(_history[0]);
            SyncOrders(PunchOrdersKind.Stool);
            SendClock();
            OpenBook(); // phase 11: prices for the watchers, off this thread
            _ = Task.Run(() => Guarded(id));
        }

        /// <summary>The bell rings after <paramref name="seconds"/> (game time), later while a fighter is still answering, but never past twice that.</summary>
        private void OpenBell(float seconds)
        {
            _bellAt = Now + seconds / Speed;
            _bellLatest = Now + (seconds + Math.Max(10f, seconds)) / Speed;
            foreach (Seat s in _seats) s.Ready = false;
        }

        private bool Stale(int id) => id != _fightId || _closed;

        /// <summary>
        /// The fight's loop, watched: an error in it used to end the loop with the room still "fighting", so nobody could
        /// leave a corner, start again or get their chips back. Now the fight is called off and the room carries on.
        /// </summary>
        private async Task Guarded(int id)
        {
            try { await RunFight(id).ConfigureAwait(false); }
            catch (Exception e)
            {
                _log.LogError(e, "Room {Id}: the Punch! fight failed", Id);
                lock (_lock) if (!Stale(id)) CallOff();
            }
        }

        /// <summary>Under the lock: no result, bets back, corners open.</summary>
        private void CallOff()
        {
            _state = 0;
            _phase = PunchRoomPhase.Over;
            _fightId++; // answers and prices still on their way belong to a fight that's gone
            _lastWinner = -1; _lastWinnerName = "";
            _lastReason = "called off: something went wrong on the server";
            foreach (Corner k in _corners) if (k != null) { k.Request = 0; k.Thinking = false; }
            foreach (Seat s in _seats) s.Ready = false;
            try { VoidOpenBets(); }
            catch (Exception e) { _log.LogError(e, "Room {Id}: couldn't give the bets back", Id); }
            Changed();
        }

        private async Task RunFight(int id)
        {
            float last = Now, acc = 0f, lastClock = 0f;
            int stepsSinceClock = 0;
            while (true)
            {
                lock (_lock)
                {
                    if (Stale(id)) return;
                    float now = Now;
                    float dt = now - last;
                    last = now;
                    if (_phase == PunchRoomPhase.PreFight || _phase == PunchRoomPhase.Break)
                    {
                        // A corner still talking holds the bell (as single-player's does), up to its limit.
                        bool talking = _corners.Any(k => k != null && k.Thinking);
                        if (talking && _bellAt < now + 1f / Speed) _bellAt = Math.Min(_bellLatest, now + 1f / Speed);
                        bool coaches = _seats.Any(s => s.UserId != null && IsConnected(s.UserId));
                        bool allReady = coaches && _seats.Where(s => s.UserId != null && IsConnected(s.UserId)).All(s => s.Ready);
                        if (now >= _bellAt || (allReady && !talking)) RingBell();
                        else if (now - lastClock > 0.5f) { SendClock(); lastClock = now; }
                        acc = 0f;
                    }
                    else if (_phase == PunchRoomPhase.Fighting)
                    {
                        acc += dt * Speed;
                        float tick = _match.Config.Dt;
                        int steps = 0;
                        while (acc >= tick && steps < 240 && _phase == PunchRoomPhase.Fighting)
                        {
                            acc -= tick;
                            steps++;
                            StepOnce();
                            stepsSinceClock++;
                        }
                        if (_phase != PunchRoomPhase.Fighting || stepsSinceClock >= 6) { SendClock(); lastClock = now; stepsSinceClock = 0; }
                        if (_phase == PunchRoomPhase.Fighting) MaybeAskFlash();
                        if (_phase == PunchRoomPhase.Over) { Finish(); return; }
                    }
                    else return;
                }
                await Task.Delay(15);
            }
        }

        /// <summary>The bell: the first round starts, or the next one after the break.</summary>
        private void RingBell()
        {
            if (_phase == PunchRoomPhase.Break)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (_cpu[i] == null) continue;
                    _match.GiveOrders(i, _cpu[i].PlanFor(_match, _match.Round + 1, out CornerLine bark), out _);
                    Bark(i, bark);
                }
                SyncOrders(PunchOrdersKind.Stool);
                for (int i = 0; i < 2; i++)
                    if (_corners[i] != null) _corners[i].Note = PunchCorner.AgreedNote(_corners[i].Talk, _match.Fighters[i].PendingOrders ?? _match.Fighters[i].Orders);
                _match.StartNextRound();
                SyncOrders(PunchOrdersKind.RoundStart);
            }
            else
            {
                for (int i = 0; i < 2; i++)
                {
                    if (_cpu[i] != null) Bark(i, _firstBarks[i]);
                    if (_corners[i] != null) _corners[i].Note = PunchCorner.AgreedNote(_corners[i].Talk, _match.Fighters[i].PendingOrders ?? _match.Fighters[i].Orders);
                }
            }
            foreach (Corner k in _corners) if (k != null) { k.Talk.Clear(); k.Thinking = false; k.Request = 0; }
            foreach (Seat s in _seats) s.Ready = false;
            _phase = PunchRoomPhase.Fighting;
            Changed();
            SendClock();
        }

        private void StepOnce()
        {
            if (_lobby.PunchFailAt > 0 && _match.Tick >= _lobby.PunchFailAt) { _lobby.PunchFailAt = 0; throw new InvalidOperationException("--punch-fail-at"); }
            for (int i = 0; i < 2; i++)
            {
                Corner k = _corners[i];
                if (k?.Late != null && PunchReport.CooldownLeft(_match, i) <= 0f && _match.GiveOrders(i, k.Late, out _)) k.Late = null;
                if (_cpu[i] != null && _cpu[i].During(_match, out CornerLine bark) != null) Bark(i, bark);
            }
            _match.Step();
            SyncOrders(PunchOrdersKind.AtTick);
            if (_match.IsOver) _phase = PunchRoomPhase.Over;
            else if (_match.Phase == PunchPhase.BetweenRounds)
            {
                _phase = PunchRoomPhase.Break;
                for (int i = 0; i < 2; i++)
                    if (_corners[i] != null) { _corners[i].Report = PunchCorner.Report(_match, i, _match.Round); _corners[i].Talk.Clear(); _corners[i].Late = null; }
                OpenBell(_lobby.PunchBreakSeconds > 0f ? _lobby.PunchBreakSeconds : _match.Config.BreakSeconds);
                Changed();
                RoundOver(); // phase 11: flash answers settle, and the board is priced again from here
            }
        }

        /// <summary>Sends every plan that changed since the last call, with how it went in.</summary>
        private void SyncOrders(PunchOrdersKind kind)
        {
            for (int i = 0; i < 2; i++)
            {
                PunchFighter f = _match.Fighters[i];
                if (ReferenceEquals(f.Orders, _sent[i])) continue;
                _sent[i] = f.Orders;
                byte[] msg = PunchCodec.Orders(new PunchOrdersInfo
                {
                    Fighter = i, Tick = _match.Tick, Round = _match.Round, Kind = kind, LastOrderTick = f.LastOrderTick, Orders = f.Orders.Clone(),
                });
                _history.Add(msg);
                ToAll(msg);
            }
        }

        private void Bark(int fighter, CornerLine bark)
        {
            if (string.IsNullOrEmpty(bark.Text)) return;
            ToAll(PunchCodec.Corner(new PunchCornerInfo { Fighter = fighter, Computer = true, Say = bark.Text, Phonemes = bark.Phonemes ?? "" }));
        }

        private void Finish()
        {
            PunchResult r = _match.Result;
            _state = 0;
            _lastWinner = r == null || r.Winner < 0 ? -1 : r.Winner;
            _lastReason = r == null ? "" : PunchReport.Headline(_match);
            _lastWinnerName = _lastWinner >= 0 ? _start.Names[_lastWinner] : "";
            foreach (Corner k in _corners) if (k != null) k.Request = 0; // answers still on their way are dropped
            SettleFight(); // phase 11
            _log.LogInformation("Room {Id}: Punch! fight over ({Reason})", Id, _lastReason);
            Changed();
        }

        // ------------------------------------------------------------------ the corners

        public string Order(Connection c, string words)
        {
            words = (words ?? "").Trim();
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (uid == null) return "sign in to coach";
                int seat = SeatOf(uid);
                if (_state != 1 || _match == null || _phase == PunchRoomPhase.Over) return "orders work during the fight";
                if (seat < 0 || _corners[seat] == null) return "only the corners can give orders";
                if (words.Length == 0) return "say something first";
                if (words.Length > Room.MaxOrderChars * 2) return $"that's too much to shout at once";
                Corner k = _corners[seat];
                bool stool = _phase == PunchRoomPhase.PreFight || _phase == PunchRoomPhase.Break;
                PunchFighter me = _match.Fighters[seat];
                PunchOrders now = me.PendingOrders ?? me.Orders;
                string message;
                if (stool)
                {
                    message = PunchCorner.DescribeBreak(_match, seat, k.Report, k.Talk, words);
                    k.Talk.Add(new CornerTurn { Coach = true, Text = words });
                }
                else
                {
                    float cd = PunchReport.CooldownLeft(_match, seat);
                    if (cd > 0f) return $"he can't take more yet ({cd:0.0} s)";
                    message = PunchVoice.Describe(_match, seat, words, k.Note);
                }
                k.Basis = now.Next();
                k.Late = null;
                PunchOrders read = PunchVoice.Keywords(words, now, out PunchReply reply, out bool understood);
                k.Understood = understood; k.KeywordReply = reply; k.Complained = read.Complain != FoulKind.None;
                var heard = new PunchCornerInfo { Fighter = seat, Words = words, Between = stool };
                PunchReply honest = understood ? PunchVoice.Limit(read, me, _match.Config) ?? reply : reply; // what his body won't let him do comes first, on the stool too
                k.KeywordReply = honest;
                if (understood && _match.GiveOrders(seat, read, out _) && !stool) heard.Reply = (byte)honest;
                ToAll(PunchCodec.Corner(heard));
                SyncOrders(PunchOrdersKind.Stool);

                // The fighter's AI: the daily budget comes before the coach's hourly count, so a refusal here doesn't use one up.
                string who = WhoIs(uid);
                string refused = null;
                if (!_lobby.Spend.TryBegin(SpendTracker.Corner, who, out decimal held)) refused = SpendTracker.UsedUp;
                else if (!_lobby.CornerOrders.TryTake(uid, out _, out int minutes))
                {
                    _lobby.Spend.Cancel(held);
                    refused = $"out of corner calls this hour, back in {minutes} min";
                }
                if (refused != null)
                {
                    k.Thinking = false; k.Request = 0;
                    if (stool) FighterSays(seat, understood ? honest : PunchReply.SayAgain);
                    else if (!understood) FighterSays(seat, PunchReply.SayAgain);
                    return refused;
                }
                int request = ++_requests;
                k.Request = request; k.Thinking = true;
                _log.LogInformation("Room {Id}: {User} tells the fighter \"{Words}\"", Id, who, HostInfo.Clip(words));
                _ = Translate(_fightId, seat, request, message, stool, held, who);
                return null;
            }
        }

        private async Task Translate(int fight, int seat, int request, string message, bool stool, decimal held, string who)
        {
            var clock = Stopwatch.StartNew();
            PunchCornerResult r;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                r = await _lobby.Corner.Translate(message, stool, cts.Token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (!(e is OperationCanceledException)) _log.LogWarning(e, "Corner translation failed in room {Id}", Id);
                r = null;
            }
            r ??= new PunchCornerResult { Error = "the fighter didn't answer" };
            _lobby.Spend.Finish(SpendTracker.Corner, held, r.Model ?? AiPricing.FallbackModel, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.CacheWriteTokens,
                who, Id, clock.ElapsedMilliseconds, r.Success);
            lock (_lock)
            {
                if (Stale(fight) || _corners[seat] == null || _corners[seat].Request != request || _match.IsOver) return;
                Corner k = _corners[seat];
                k.Thinking = false; k.Request = 0;
                if (stool) StoolAnswered(seat, k, r);
                else ShoutAnswered(seat, k, r);
            }
        }

        /// <summary>Single-player's AiAnswered: a better reading of the shout, quietly, or the answer the keywords couldn't give.</summary>
        private void ShoutAnswered(int seat, Corner k, PunchCornerResult r)
        {
            if (!r.Success)
            {
                if (!k.Understood) FighterSays(seat, PunchReply.SayAgain);
                return;
            }
            PunchFighter me = _match.Fighters[seat];
            PunchOrders basis = me.PendingOrders ?? me.Orders;
            PunchOrders ai = PunchVoice.FromWire(k.Basis ?? basis, r.Guard, r.Aggression, r.Target, r.Range, r.Tempo, r.Focus, r.GetUpAt, r.Head, r.Dirty, r.Foul, r.Complain, r.Showboat, r.Combo, r.Pattern);
            PunchReply said = PunchVoice.ReplyFromWire(r.Reply, PunchReply.GotIt);
            if (k.Complained) ai.Complain = FoulKind.None; // the ref heard it already
            if (k.Understood)
            {
                if (!Same(ai, basis) && !_match.RefineOrders(seat, ai) && !_match.GiveOrders(seat, ai, out _)) k.Late = ai;
            }
            else if (said == PunchReply.SayAgain || Same(ai, basis)) FighterSays(seat, said == PunchReply.SayAgain ? said : PunchReply.GotIt);
            else if (_match.GiveOrders(seat, ai, out _)) FighterSays(seat, PunchVoice.Limit(ai, me, _match.Config) ?? said);
            SyncOrders(_phase == PunchRoomPhase.Fighting ? PunchOrdersKind.AtTick : PunchOrdersKind.Stool);
        }

        /// <summary>Single-player's BreakAnswered: the plan for next round, and the fighter's own words.</summary>
        private void StoolAnswered(int seat, Corner k, PunchCornerResult r)
        {
            if (!r.Success)
            {
                FighterSays(seat, k.Understood ? k.KeywordReply : PunchReply.SayAgain);
                return;
            }
            PunchOrders ai = PunchVoice.FromWire(k.Basis ?? _match.Fighters[seat].Orders, r.Guard, r.Aggression, r.Target, r.Range, r.Tempo, r.Focus, r.GetUpAt, r.Head, r.Dirty, r.Foul, r.Complain, r.Showboat, r.Combo, r.Pattern);
            // The bell may have rung while it thought. Right behind an order just given it still goes in; otherwise it's too
            // late, and it mustn't use up the coach's next shout.
            if (_phase == PunchRoomPhase.Fighting) { _match.RefineOrders(seat, ai); return; }
            _match.GiveOrders(seat, ai, out _);
            SyncOrders(PunchOrdersKind.Stool);
            string say = string.IsNullOrWhiteSpace(r.Say) ? PunchVoice.ReplyText(PunchReply.GotIt) : r.Say.Trim();
            if (say.Length > 120) say = say.Substring(0, 120);
            k.Talk.Add(new CornerTurn { Coach = false, Text = say });
            ToAll(PunchCodec.Corner(new PunchCornerInfo { Fighter = seat, Say = say, Phonemes = r.Phonemes ?? "", Between = true }));
        }

        private void FighterSays(int seat, PunchReply reply)
        {
            Corner k = _corners[seat];
            bool stool = _phase == PunchRoomPhase.PreFight || _phase == PunchRoomPhase.Break;
            if (stool) k?.Talk.Add(new CornerTurn { Coach = false, Text = PunchVoice.ReplyText(reply) });
            ToAll(PunchCodec.Corner(new PunchCornerInfo { Fighter = seat, Reply = (byte)reply, Between = stool }));
        }

        private static bool Same(PunchOrders a, PunchOrders b) => a.Complain == b.Complain && a.SamePlan(b);

        // ------------------------------------------------------------------ the other games' features

        public string SlowMo(Connection c, bool on) => NotHere;
        public string PressButton(Connection c, OrderButton b) => NotHere;
        public string UseAbility(Connection c) => NotHere;
        public string PickAbility(Connection c, AbilityType a) => NotHere;
        public string CoachNote(Connection c, string note) => NotHere;
        public string CancelCoach(Connection c) => NotHere;
        public string SalvoPickItem(Connection c, SalvoItem item) => NotHere;
        public string SalvoBuy(Connection c, SalvoItem item) => NotHere;
        public void SalvoHold(Connection c, bool on) { }
        public void SalvoResync(Connection c) { }
        public string SalvoSkip(Connection c) => NotHere;
    }
}
