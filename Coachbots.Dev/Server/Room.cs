using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// One room: its rules, up to 4 seats, the people in it, and its match. The server's match is the only real one: it
    /// steps at 60 ticks a second (times the room's speed) and sends everyone in the room a frame every third tick.
    /// Rules (designer 2026-12-16): players pick a free seat; empty seats get random sample bots; each person presses
    /// READY and the host starts once all are ready; a player who drops mid-match keeps their robot fighting and their seat.
    /// Live orders (phase 4): each player orders only their own robot; the words go to the order translator and the answer
    /// back to that player only; order text is blanked in the frames everyone gets and revealed after the match. Opening
    /// the order line slows the match to x0.25 for everyone, up to 10 s per player per match (designer 2026-12-16).
    /// </summary>
    public sealed class Room
    {
        public const int TicksPerFrame = 3;
        private const int MaxSeats = 4;
        public const float SlowMoFactor = 0.25f;
        public const float SlowMoBudget = 10f;
        public const int MaxOrderChars = 160;

        private sealed class Seat
        {
            public string UserId, Name = "", Bot = "";
            public bool Ready;
            public void Clear() { UserId = null; Name = ""; Ready = false; }
        }

        private readonly object _lock = new object();
        private readonly List<Connection> _members = new List<Connection>();
        private readonly Seat[] _seats = Enumerable.Range(0, MaxSeats).Select(_ => new Seat()).ToArray();
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private readonly Random _rng = new Random();
        private RoomConfig _config;
        private string _hostUserId;
        private byte _state; // 0 waiting, 1 playing
        private Match _match;
        private MatchStartInfo _start;
        private int _lastWinner = -2;
        private string _lastReason = "", _lastWinnerName = "";
        private bool _closed;

        // Live orders and slow-mo for the running match. Match state is only touched on the match loop's thread:
        // requests from connections are queued as work for it.
        private readonly ConcurrentQueue<Action<Match>> _loopWork = new ConcurrentQueue<Action<Match>>();
        private readonly Dictionary<string, float> _slowLeft = new Dictionary<string, float>();
        private readonly List<string> _slowHolders = new List<string>();
        private readonly bool[] _orderBusy = new bool[MaxSeats];
        private readonly List<OrderLogEntry> _orderLog = new List<OrderLogEntry>();

        public string Id { get; }

        public Room(string id, RoomConfig config, Lobby lobby, ILogger log)
        {
            Id = id; _config = config.Clone(); _lobby = lobby; _log = log;
        }

        // ------------------------------------------------------------------ views

        public RoomInfo Info()
        {
            lock (_lock)
                return new RoomInfo
                {
                    Id = Id, Name = DisplayName(), State = _state, Robots = _config.Robots,
                    Humans = _seats.Take(_config.Robots).Count(s => s.UserId != null), Watchers = WatcherCount(),
                    Teams = _config.Teams, Drones = _config.Drones, HostName = NameOf(_hostUserId),
                };
        }

        private string DisplayName() => string.IsNullOrWhiteSpace(_config.Name) ? $"{NameOf(_hostUserId)}'S ROOM" : _config.Name;

        private string NameOf(string userId)
        {
            if (userId == null) return "";
            foreach (Connection c in _members) if (c.User?.Id == userId) return c.User.Name;
            foreach (Seat s in _seats) if (s.UserId == userId) return s.Name;
            return "";
        }

        private bool IsConnected(string userId) => userId != null && _members.Any(c => c.User?.Id == userId);
        private int SeatOf(string userId) => userId == null ? -1 : Array.FindIndex(_seats, 0, _config.Robots, s => s.UserId == userId);
        private int WatcherCount() => _members.Count(c => SeatOf(c.User?.Id) < 0);

        private RoomStateInfo State() => new RoomStateInfo
        {
            Id = Id, Config = _config.Clone(), State = _state, HostUserId = _hostUserId, Watchers = WatcherCount(),
            Seats = _seats.Take(_config.Robots).Select(s => new SeatInfo
            {
                UserId = s.UserId, Name = s.Name, Bot = s.Bot, Ready = s.Ready, Connected = IsConnected(s.UserId),
            }).ToArray(),
            LastWinner = _lastWinner, LastReason = _lastReason, LastWinnerName = _lastWinnerName,
        };

        private void Changed() => Broadcast(Codec.RoomState(State()));

        // ------------------------------------------------------------------ people

        /// <summary>Adds someone to the room; <paramref name="seat"/> seats them at once (the creator takes seat 0).</summary>
        public void Add(Connection c, int seat = -1)
        {
            lock (_lock)
            {
                if (!_members.Contains(c)) _members.Add(c);
                c.Room = this;
                if (_hostUserId == null && c.User != null) _hostUserId = c.User.Id;
                if (seat >= 0 && seat < _config.Robots && c.User != null && _seats[seat].UserId == null)
                {
                    _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name;
                }
                Changed();
                if (_state == 1 && _start != null)
                {
                    c.Send(Codec.MatchStart(_start)); // joining mid-match: frames follow from here
                    SendStatus(c);
                    c.Send(Codec.SlowMoState(SlowMoNow()));
                }
            }
        }

        public void Remove(Connection c)
        {
            bool close;
            lock (_lock)
            {
                _members.Remove(c);
                if (c.Room == this) c.Room = null;
                string uid = c.User?.Id;
                if (uid != null && !IsConnected(uid))
                {
                    // Waiting: their seat opens. Playing: their robot fights on and the seat stays theirs until the end.
                    int seat = SeatOf(uid);
                    if (seat >= 0 && _state == 0) _seats[seat].Clear();
                    if (_slowHolders.Remove(uid)) SendSlowMoState();
                    if (_hostUserId == uid) PickNewHost();
                }
                close = _members.Count == 0 && _state == 0;
                if (!close) Changed();
                if (close) _closed = true;
            }
            if (close) _lobby.Close(this);
        }

        private void PickNewHost()
        {
            _hostUserId = null;
            foreach (Seat s in _seats.Take(_config.Robots)) if (IsConnected(s.UserId)) { _hostUserId = s.UserId; return; }
            foreach (Connection m in _members) if (m.User != null) { _hostUserId = m.User.Id; return; }
        }

        // ------------------------------------------------------------------ requests (each returns an error, or null when done)

        public string TakeSeat(Connection c, int seat)
        {
            lock (_lock)
            {
                if (c.User == null) return "sign in to take a seat";
                if (_state != 0) return "wait for this match to end";
                if (seat < 0 || seat >= _config.Robots) return "no such seat";
                if (_seats[seat].UserId == c.User.Id) return null;
                if (_seats[seat].UserId != null) return "that seat is taken";
                int old = SeatOf(c.User.Id);
                string bot = old >= 0 ? _seats[old].Bot : "";
                if (old >= 0) _seats[old].Clear();
                _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name; _seats[seat].Bot = bot; _seats[seat].Ready = false;
                Changed();
                return null;
            }
        }

        public string LeaveSeat(Connection c)
        {
            lock (_lock)
            {
                if (_state != 0) return "wait for this match to end";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "you're not in a seat";
                _seats[seat].Clear();
                Changed();
                return null;
            }
        }

        public string PickBot(Connection c, string bot)
        {
            lock (_lock)
            {
                if (_state != 0) return "wait for this match to end";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a seat first";
                if (!string.IsNullOrEmpty(bot) && MatchSetup.MakeSample(bot) == null) return $"unknown bot '{bot}'";
                _seats[seat].Bot = bot ?? "";
                Changed();
                return null;
            }
        }

        public string SetReady(Connection c, bool ready)
        {
            lock (_lock)
            {
                if (_state != 0) return "wait for this match to end";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a seat first";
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
                if (_state != 0) return "wait for this match to end";
                for (int i = config.Robots; i < MaxSeats; i++) _seats[i].Clear(); // people in removed seats become watchers
                foreach (Seat s in _seats) s.Ready = false;                          // new rules: everyone confirms again
                _config = config.Clone();
                Changed();
                return null;
            }
        }

        /// <summary>Starts the match: host only, once every seated person is ready.</summary>
        public string Start(Connection c)
        {
            lock (_lock)
            {
                if (c.User == null || c.User.Id != _hostUserId) return "only the host can start";
                if (_state != 0) return "the match already started";
                Seat[] used = _seats.Take(_config.Robots).ToArray();
                if (!used.Any(s => s.UserId != null)) return "take a seat first";
                if (used.Any(s => s.UserId != null && !s.Ready)) return "waiting for everyone to be ready";

                var bots = new string[used.Length];
                var names = new string[used.Length];
                var owners = new string[used.Length];
                for (int i = 0; i < used.Length; i++)
                {
                    bool human = used[i].UserId != null;
                    bots[i] = human && used[i].Bot.Length > 0 ? used[i].Bot : MatchSetup.RandomSample(_rng);
                    names[i] = human ? used[i].Name : bots[i];
                    owners[i] = used[i].UserId;
                }
                MatchSettings settings = MatchSetup.FromRoom(_config, bots, _rng);
                _match = MatchSetup.Build(settings, names);
                _start = new MatchStartInfo
                {
                    RoomId = Id, Settings = settings, Names = names, Owners = owners,
                    Chassis = _match.Robots.Select(r => r.Chassis).ToArray(), Teams = _match.Robots.Select(r => r.Team).ToArray(),
                };
                _state = 1;
                _slowLeft.Clear();
                _slowHolders.Clear();
                Array.Clear(_orderBusy, 0, _orderBusy.Length);
                _orderLog.Clear();
                while (_loopWork.TryDequeue(out _)) { }
                foreach (string uid in owners) if (uid != null) _slowLeft[uid] = SlowMoBudget;
                Changed();
                Broadcast(Codec.MatchStart(_start));
                Broadcast(Codec.FrameMessage(Frame.Capture(_match, 0)));
                foreach (Connection m in _members) SendStatus(m);
                _log.LogInformation("Room {Id} started: {Bots}, arena {Arena}, seed {Seed}", Id, string.Join(", ", bots), settings.Arena, settings.Seed);
            }
            _ = Task.Run(RunLoop);
            return null;
        }

        // ------------------------------------------------------------------ the match

        private async Task RunLoop()
        {
            Match m = _match;
            float speed = _start.Settings.Speed;
            int sentEvents = m.Events.Count;
            double dt = m.Config.Dt;
            var clock = Stopwatch.StartNew();
            double lastReal = 0, simTime = 0, nextStatus = 0;
            string error = null;
            try
            {
                while (!m.IsOver)
                {
                    double now = clock.Elapsed.TotalSeconds, realDt = Math.Min(0.25, now - lastReal);
                    lastReal = now;
                    while (_loopWork.TryDequeue(out Action<Match> work)) work(m);
                    bool slow = DrainSlowMo((float)realDt, now >= nextStatus);
                    if (now >= nextStatus) nextStatus = now + 0.25;
                    simTime += realDt * speed * (slow ? SlowMoFactor : 1f);
                    int due = (int)(simTime / dt);
                    while (m.Tick < due && !m.IsOver)
                    {
                        m.Step();
                        if (m.Tick % TicksPerFrame == 0 || m.IsOver)
                        {
                            Frame f = Frame.Capture(m, sentEvents);
                            sentEvents = m.Events.Count;
                            Broadcast(Codec.FrameMessage(Redact(f)));
                        }
                    }
                    await Task.Delay(4);
                }
                MatchResult r = m.Result;
                Broadcast(Codec.MatchEnd(new MatchEndInfo { Winner = r.Winner, Reason = r.Reason ?? "", Ticks = r.Ticks, StateHash = m.StateHash() }));
                lock (_lock)
                {
                    _slowHolders.Clear();
                    SendSlowMoState();
                    Broadcast(Codec.MatchOrders(_orderLog.ToList())); // the reveal: every order of the match, for everyone
                }
                _log.LogInformation("Room {Id} finished in {Seconds:0.0}s: {Reason}", Id, r.Seconds, r.Reason);
            }
            catch (Exception e)
            {
                _log.LogError(e, "Room {Id} match failed", Id);
                error = "the match stopped because of a server error";
                Broadcast(Codec.Error(error));
            }

            bool close;
            lock (_lock)
            {
                MatchResult r = m.IsOver ? m.Result : null;
                _lastWinner = r?.Winner ?? -1;
                _lastReason = error ?? r?.Reason ?? "";
                _lastWinnerName = r == null || r.Winner < 0 ? "" : m.Teams ? (r.Winner == 0 ? "CYAN TEAM" : "MAGENTA TEAM") : _start.Names[r.Winner];
                _state = 0;
                // Back to waiting: everyone confirms again, and seats of people who left open up.
                foreach (Seat s in _seats)
                {
                    s.Ready = false;
                    if (s.UserId != null && !IsConnected(s.UserId)) s.Clear();
                }
                if (_hostUserId == null || !IsConnected(_hostUserId)) PickNewHost();
                _match = null; _start = null;
                close = _members.Count == 0;
                if (close) _closed = true; else Changed();
            }
            if (close) _lobby.Close(this);
        }

        private void Broadcast(byte[] msg)
        {
            lock (_lock) foreach (Connection c in _members) c.Send(msg);
        }

        private void SendTo(string userId, byte[] msg)
        {
            lock (_lock) foreach (Connection c in _members) if (c.User?.Id == userId) c.Send(msg);
        }

        // ------------------------------------------------------------------ live orders and slow-mo

        /// <summary>Order text stays private during play: everyone's frames get the event with its words blanked.</summary>
        private static Frame Redact(Frame f)
        {
            for (int i = 0; i < f.Events.Length; i++)
            {
                SimEvent e = f.Events[i];
                if (e.Type != SimEventType.OrdersGiven) continue;
                f.Events[i] = new SimEvent
                {
                    Tick = e.Tick, Type = e.Type, Robot = e.Robot, OtherRobot = e.OtherRobot, Part = e.Part, Weapon = e.Weapon,
                    Value = e.Value, Value2 = e.Value2, Position = e.Position, Text = "", Text2 = "",
                };
            }
            return f;
        }

        private void SendStatus(Connection c)
        {
            string uid = c.User?.Id;
            int robot = _state == 1 && _start != null && uid != null ? Array.IndexOf(_start.Owners, uid) : -1;
            c.Send(Codec.PlayerStatus(new PlayerStatusInfo
            {
                Robot = robot, SlowMoLeft = uid != null && _slowLeft.TryGetValue(uid, out float left) ? left : 0f, SlowMoBudget = SlowMoBudget,
                OrdersLeft = uid == null ? 0 : _lobby.Limiter.Left(uid), OrdersPerHour = _lobby.Limiter.PerHour,
            }));
        }

        private void SendStatusTo(string userId)
        {
            foreach (Connection c in _members) if (c.User?.Id == userId) SendStatus(c);
        }

        private SlowMoInfo SlowMoNow() => new SlowMoInfo
        {
            On = _slowHolders.Count > 0, Factor = _slowHolders.Count > 0 ? SlowMoFactor : 1f,
            Who = string.Join(" AND ", _slowHolders.Select(NameOf)),
        };

        private void SendSlowMoState() => Broadcast(Codec.SlowMoState(SlowMoNow()));

        /// <summary>Opens or closes this player's slow-mo (the order line). Ignored when out of budget or not playing.</summary>
        public string SlowMo(Connection c, bool on)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (_state != 1 || uid == null || _start == null || Array.IndexOf(_start.Owners, uid) < 0) return null;
                bool holding = _slowHolders.Contains(uid);
                if (on && !holding && _slowLeft.TryGetValue(uid, out float left) && left > 0f) _slowHolders.Add(uid);
                else if (!on && holding) _slowHolders.Remove(uid);
                else return null;
                SendSlowMoState();
                return null;
            }
        }

        /// <summary>Spends slow-mo from everyone holding it. Returns true while the match is slowed.</summary>
        private bool DrainSlowMo(float realDt, bool sendStatus)
        {
            lock (_lock)
            {
                if (_slowHolders.Count == 0) return false;
                bool changed = false;
                foreach (string uid in _slowHolders.ToList())
                {
                    float left = Math.Max(0f, _slowLeft[uid] - realDt);
                    _slowLeft[uid] = left;
                    if (left <= 0f) { _slowHolders.Remove(uid); changed = true; SendStatusTo(uid); }
                    else if (sendStatus) SendStatusTo(uid);
                }
                if (changed) SendSlowMoState();
                return _slowHolders.Count > 0;
            }
        }

        /// <summary>A live order for the player's own robot. Checks happen on the match thread; the answer goes to them only.</summary>
        public string Order(Connection c, string words)
        {
            words = (words ?? "").Trim();
            string uid;
            int robot;
            lock (_lock)
            {
                uid = c.User?.Id;
                if (uid == null) return "sign in to give orders";
                if (_state != 1 || _start == null) return "orders work during a match";
                robot = Array.IndexOf(_start.Owners, uid);
                if (robot < 0) return "only players can give orders";
                if (words.Length == 0) return "say something first";
                if (words.Length > MaxOrderChars) return $"orders are {MaxOrderChars} characters at most";
                if (_orderBusy[robot]) { Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = "your robot is still taking its last orders" }); return null; }
                _orderBusy[robot] = true;
            }
            _loopWork.Enqueue(m => BeginOrder(m, uid, robot, words));
            return null;
        }

        private void Reply(string uid, OrderReplyInfo info)
        {
            info.OrdersLeft = _lobby.Limiter.Left(uid);
            SendTo(uid, Codec.OrderReply(info));
        }

        private void Free(int robot) { lock (_lock) _orderBusy[robot] = false; }

        /// <summary>On the match thread: cooldown and limit checks, then the translator call (off the thread).</summary>
        private void BeginOrder(Match m, string uid, int robot, string words)
        {
            float wait = m.OrderCooldownLeft(robot);
            if (m.IsOver) { Free(robot); Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = "the match is over" }); return; }
            if (_lobby.Limiter.Left(uid) == 0 && !_lobby.Limiter.TryTake(uid, out _, out int mins))
            {
                Free(robot);
                Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = $"out of orders this hour, back in {mins} min" });
                return;
            }
            if (wait > 0f) { Free(robot); Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Cooldown = wait, Error = $"next order in {wait:0.0} s" }); return; }
            if (!_lobby.Limiter.TryTake(uid, out _, out int minutes))
            {
                Free(robot);
                Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = $"out of orders this hour, back in {minutes} min" });
                return;
            }
            Robot r = m.Robots[robot];
            string line = OrderKeys.RobotLine(r), situation = OrderKeys.Situation(m, robot);
            CoachOrders current = r.Orders;
            _ = Task.Run(async () =>
            {
                OrderOutcome o;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    o = await _lobby.Orders.Translate(line, words, current, situation, cts.Token);
                }
                catch (Exception e)
                {
                    _log.LogWarning(e, "Order translation failed in room {Id}", Id);
                    o = new OrderOutcome { Ok = false, Error = "the order couldn't be translated" };
                }
                if (!o.Ok)
                {
                    Free(robot);
                    Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = o.Error, Milliseconds = o.Milliseconds });
                    return;
                }
                _loopWork.Enqueue(m2 => FinishOrder(m2, m, uid, robot, words, o));
            });
        }

        /// <summary>On the match thread: applies translated orders (if it's still the same match) and tells the player.</summary>
        private void FinishOrder(Match now, Match sentFor, string uid, int robot, string words, OrderOutcome o)
        {
            Free(robot);
            if (now != sentFor || now.IsOver) { Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = "the match ended first" }); return; }
            if (!now.GiveOrders(robot, o.Orders, out float wait))
            {
                Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Cooldown = wait, Error = $"next order in {wait:0.0} s" });
                return;
            }
            string summary = o.Orders.ToString();
            lock (_lock)
                _orderLog.Add(new OrderLogEntry { Time = now.Time, Robot = robot, Player = NameOf(uid), Words = words, Summary = summary, Reply = o.Reply ?? "" });
            Reply(uid, new OrderReplyInfo
            {
                Ok = true, Robot = robot, Words = words, Reply = o.Reply ?? "", Summary = summary, Cooldown = now.Config.OrderCooldownSeconds,
                Milliseconds = o.Milliseconds,
            });
        }

        public bool Closed { get { lock (_lock) return _closed; } }
    }
}
