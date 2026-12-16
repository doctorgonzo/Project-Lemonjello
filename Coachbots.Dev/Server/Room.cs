using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// </summary>
    public sealed class Room
    {
        public const int TicksPerFrame = 3;
        private const int MaxSeats = 4;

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
                if (_state == 1 && _start != null) c.Send(Codec.MatchStart(_start)); // joining mid-match: frames follow from here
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
                Changed();
                Broadcast(Codec.MatchStart(_start));
                Broadcast(Codec.FrameMessage(Frame.Capture(_match, 0)));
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
            string error = null;
            try
            {
                while (!m.IsOver)
                {
                    int due = (int)(clock.Elapsed.TotalSeconds * speed / dt);
                    while (m.Tick < due && !m.IsOver)
                    {
                        m.Step();
                        if (m.Tick % TicksPerFrame == 0 || m.IsOver)
                        {
                            Frame f = Frame.Capture(m, sentEvents);
                            sentEvents = m.Events.Count;
                            Broadcast(Codec.FrameMessage(f));
                        }
                    }
                    await Task.Delay(4);
                }
                MatchResult r = m.Result;
                Broadcast(Codec.MatchEnd(new MatchEndInfo { Winner = r.Winner, Reason = r.Reason ?? "", Ticks = r.Ticks, StateHash = m.StateHash() }));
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

        public bool Closed { get { lock (_lock) return _closed; } }
    }
}
