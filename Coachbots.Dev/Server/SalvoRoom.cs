using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Salvo.Samples;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// A SALVO room (step 4): 2 to 6 seats, a series of BestOf rounds, each round a fresh map. Players pick a gunner
    /// (PickBot with a gunner key, "" = random) and press READY; the host starts; empty seats get sample computer gunners.
    /// Each round opens with the shop (until its clock runs out or every connected player is READY). Then volleys: the
    /// 15 s shot clock runs, players speak to their gunners (Order) and pick weapons; at the buzzer the volley waits up to
    /// the 4 s grace for translations, then fires. Once every standing player's order is in, it fires without the rest of the clock. The server plays the volley at once and sends its orders and state hash
    /// (SalvoVolley); clients replay it, and the server waits the flight time before the next clock. Words, picks and
    /// gunner replies go only to their player until the volley fires. Gunner calls count against the daily AI budget and
    /// the player's hourly gunner orders. All series state is touched under the room's lock.
    /// </summary>
    public sealed class SalvoRoom : IGameRoom
    {
        private const string NotHere = "this is a SALVO room";

        private sealed class Seat
        {
            public string UserId, Name = "", Gunner = "";
            public bool Ready;
            public void Clear() { UserId = null; Name = ""; Gunner = ""; Ready = false; }
        }

        /// <summary>What a gunner call holds against the daily budget, handed from Order to the translator.</summary>
        private sealed class Claim { public decimal Held; public string Who; }

        private readonly object _lock = new object();
        private readonly List<Connection> _members = new List<Connection>();
        private readonly Seat[] _seats = Enumerable.Range(0, MatchSetup.SalvoMaxSeats).Select(_ => new Seat()).ToArray();
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private readonly Random _rng = new Random();
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private RoomConfig _config;
        private string _hostUserId;
        private byte _state; // 0 waiting, 1 playing
        private bool _closed;
        private int _lastWinner = -2;
        private string _lastReason = "", _lastWinnerName = "";

        // The series. _seriesId changes with each series and when the room closes, so a stale loop stops.
        private int _seriesId;
        private SalvoSeries _series;
        private SalvoCrew _crew;
        private SalvoRoomPhase _phase = SalvoRoomPhase.Waiting;
        private float _shopEnds;
        private string[] _owners = Array.Empty<string>();   // per cannon: the player's account id, or null for a computer
        private string[] _gunners = Array.Empty<string>();  // per cannon: gunner key or sample gunner name
        private bool _allIn;                                 // the last panel sent said every order is in
        private bool _skip;                                  // the players are all out and one asked for the result
        private readonly Dictionary<string, float> _resyncs = new Dictionary<string, float>(); // per watcher or player: their last resync
        private SalvoRoundStartInfo _roundInfo;
        private readonly List<SalvoVolleyInfo> _volleys = new List<SalvoVolleyInfo>();
        private Claim _claim;

        public string Id { get; }

        public SalvoRoom(string id, RoomConfig config, Lobby lobby, ILogger log)
        {
            Id = id; _config = config.Clone(); _lobby = lobby; _log = log;
        }

        private float Now => (float)_watch.Elapsed.TotalSeconds;

        // ------------------------------------------------------------------ views

        public RoomInfo Info()
        {
            lock (_lock)
                return new RoomInfo
                {
                    Id = Id, Name = DisplayName(), State = _state, Robots = _config.Robots,
                    Humans = _seats.Take(_config.Robots).Count(s => s.UserId != null), Watchers = WatcherCount(),
                    Teams = _config.Teams, Drones = 0, HostName = NameOf(_hostUserId), Mode = GameMode.Salvo,
                };
        }

        public bool Closed { get { lock (_lock) return _closed; } }

        private string DisplayName() => string.IsNullOrWhiteSpace(_config.Name) ? $"{NameOf(_hostUserId)}'S SALVO" : _config.Name;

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
        private string WhoIs(string uid) => $"{NameOf(uid)} ({uid})";

        private static SalvoGunnerPersonality? Personality(string key)
        {
            foreach (SalvoGunnerPersonality p in SalvoGunners.All) if (string.Equals(SalvoGunners.Key(p), key, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        private RoomStateInfo State() => new RoomStateInfo
        {
            Id = Id, Config = _config.Clone(), State = _state, HostUserId = _hostUserId, Watchers = WatcherCount(),
            Seats = _seats.Take(_config.Robots).Select(s => new SeatInfo
            {
                UserId = s.UserId, Name = s.Name, Bot = s.Gunner, BotName = Personality(s.Gunner) is SalvoGunnerPersonality p ? SalvoGunners.Title(p) : "",
                Ready = s.Ready, Connected = IsConnected(s.UserId),
            }).ToArray(),
            LastWinner = _lastWinner, LastReason = _lastReason, LastWinnerName = _lastWinnerName,
            Series = new SeriesInfo
            {
                BestOf = _series?.Config.BestOf ?? _config.BestOf, Round = _series?.Round ?? 0,
                Wins = _series?.Players.Select(x => x.Wins).ToArray() ?? Array.Empty<int>(),
                RoundWinners = _series?.RoundResults.Select(r => r.Draw ? -1 : r.WinnerTeam).ToArray() ?? Array.Empty<int>(),
                Winner = _series != null && _series.Over ? _series.WinnerTeam : -1,
            },
        };

        /// <summary>The SALVO panel as one viewer sees it: their own aim, pick and reply only.</summary>
        private SalvoStateInfo SalvoStateFor(string viewer)
        {
            var s = new SalvoStateInfo { Phase = _phase, BestOf = _series?.Config.BestOf ?? _config.BestOf };
            float now = Now;
            if (_phase == SalvoRoomPhase.Shop) s.SecondsLeft = Math.Max(0f, _shopEnds - now);
            else if (_phase == SalvoRoomPhase.Clock && _crew != null)
            {
                if (now < _crew.Desk.ClockEndsAt) s.SecondsLeft = _crew.Desk.ClockEndsAt - now;
                else { s.Phase = SalvoRoomPhase.Grace; s.SecondsLeft = Math.Max(0f, _crew.Desk.GraceEndsAt - now); }
            }
            if (_series == null) return s;
            SalvoMatch m = _series.Match;
            bool inPlay = _series.Phase == SalvoSeriesPhase.Playing && m != null;
            s.Round = _series.Round;
            s.Turn = m?.Turn ?? 0;
            s.Wind = m?.Wind ?? 0f;
            s.Players = new SalvoPlayerInfo[_series.Players.Count];
            for (int i = 0; i < s.Players.Length; i++)
            {
                SalvoPlayer p = _series.Players[i];
                var x = new SalvoPlayerInfo
                {
                    Name = p.Name, Team = p.Team, Computer = p.IsComputer, Gunner = _gunners[i], Money = p.Money, Wins = p.Wins,
                    Shield = inPlay ? m.Cannons[i].Shield : p.PendingShield, Ordered = inPlay && !p.IsComputer && _crew.Desk.HasOrder(i),
                    Connected = !p.IsComputer && IsConnected(_owners[i]),
                    Ready = !p.IsComputer && SeatOf(_owners[i]) is int seat && seat >= 0 && _seats[seat].Ready,
                };
                for (int k = 1; k < SalvoItems.Count; k++) x.Items[k] = inPlay ? m.Cannons[i].Count((SalvoItem)k) : p.Count((SalvoItem)k);
                x.TakeTotals(p);
                s.Players[i] = x;
            }
            s.AllIn = s.Phase == SalvoRoomPhase.Clock && inPlay && _crew.AllIn(Away);
            s.RoundLimits = _series.RoundResults.Select(r => r.Reason == "turn limit" ? 1 : 0).ToArray();
            s.RoundWinners = _series.RoundResults.Select(r => r.Draw ? -1 : r.WinnerTeam).ToArray();
            s.Winner = _series.Over ? _series.WinnerTeam : -1;
            s.Me = viewer == null ? -1 : Array.IndexOf(_owners, viewer);
            if (s.Me >= 0 && _crew?.Members[s.Me] != null)
            {
                s.MyItem = _crew.Desk.ItemOf(s.Me);
                SalvoAim aim = _crew.AimOf(s.Me);
                s.MyAngle = aim.Angle; s.MyPower = aim.Power;
            }
            return s;
        }

        /// <summary>Everyone gets the room state.</summary>
        private void Changed()
        {
            lock (_lock)
            {
                byte[] msg = Codec.RoomState(State());
                foreach (Connection c in _members) c.Send(msg);
            }
        }

        /// <summary>Everyone gets the SALVO panel, each with their own hidden part.</summary>
        private void Broadcast()
        {
            lock (_lock) foreach (Connection c in _members) c.Send(SalvoCodec.State(SalvoStateFor(c.User?.Id)));
        }

        private void SendTo(string uid, byte[] msg)
        {
            lock (_lock) foreach (Connection c in _members) if (c.User?.Id == uid) c.Send(msg);
        }

        // ------------------------------------------------------------------ people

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
                // Joining mid-round: the round and its volleys so far, for the mirror to catch up.
                SendRoundSoFar(c);
                c.Send(SalvoCodec.State(SalvoStateFor(c.User?.Id)));
            }
        }

        private void SendRoundSoFar(Connection c)
        {
            if (_state != 1 || _roundInfo == null) return;
            c.Send(SalvoCodec.Round(_roundInfo));
            foreach (SalvoVolleyInfo v in _volleys) c.Send(SalvoCodec.Volley(v));
        }

        /// <summary>Their copy of the round drifted from ours: the round and its volleys again (at most every 3 s each).</summary>
        public void SalvoResync(Connection c)
        {
            lock (_lock)
            {
                string who = c.User?.Id ?? "#" + c.Id;
                if (_resyncs.TryGetValue(who, out float at) && Now - at < 3f) return;
                _resyncs[who] = Now;
                _log.LogWarning("Room {Id}: {User}'s copy of round {Round} drifted; sending it again", Id, c.User?.Name ?? "a watcher", _series?.Round ?? 0);
                SendRoundSoFar(c);
                c.Send(SalvoCodec.State(SalvoStateFor(c.User?.Id)));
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
                    int cannon = Array.IndexOf(_owners, uid);
                    if (cannon >= 0) _crew?.Desk.Hold(cannon, false);
                    // Waiting: their seat opens. Playing: their cannon stays (silent) and the seat stays theirs.
                    int seat = SeatOf(uid);
                    if (seat >= 0 && _state == 0) _seats[seat].Clear();
                    if (_hostUserId == uid) PickNewHost();
                }
                // Nobody left to watch: a running series stops too (computers alone could play on for minutes).
                close = _members.Count == 0;
                if (close) { _closed = true; _seriesId++; }
                else { Changed(); if (_state == 1) Broadcast(); }
            }
            if (close) _lobby.Close(this);
        }

        private void PickNewHost()
        {
            _hostUserId = null;
            foreach (Seat s in _seats.Take(_config.Robots)) if (IsConnected(s.UserId)) { _hostUserId = s.UserId; return; }
            foreach (Connection m in _members) if (m.User != null) { _hostUserId = m.User.Id; return; }
        }

        // ------------------------------------------------------------------ seats and settings

        public string TakeSeat(Connection c, int seat)
        {
            lock (_lock)
            {
                if (c.User == null) return "sign in to take a seat";
                if (_state != 0) return "seats are locked until the series ends";
                if (seat < 0 || seat >= _config.Robots) return "no such seat";
                if (_seats[seat].UserId == c.User.Id) return null;
                if (_seats[seat].UserId != null) return "that seat is taken";
                int old = SeatOf(c.User.Id);
                string gunner = old >= 0 ? _seats[old].Gunner : "";
                if (old >= 0) _seats[old].Clear();
                _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name; _seats[seat].Gunner = gunner; _seats[seat].Ready = false;
                Changed();
                return null;
            }
        }

        public string LeaveSeat(Connection c)
        {
            lock (_lock)
            {
                if (_state != 0) return "seats are locked until the series ends";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "you're not in a seat";
                _seats[seat].Clear();
                Changed();
                return null;
            }
        }

        /// <summary>The seat's gunner: a gunner key (cocky_ace, nervous_rookie, old_veteran, by_the_book) or "" for random.</summary>
        public string PickBot(Connection c, string gunner)
        {
            lock (_lock)
            {
                if (_state != 0) return "pick your gunner before the series";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a seat first";
                gunner = (gunner ?? "").Trim();
                if (gunner.Length > 0)
                {
                    SalvoGunnerPersonality? p = Personality(gunner);
                    if (p == null) return $"unknown gunner '{gunner}'";
                    gunner = SalvoGunners.Key(p.Value);
                }
                _seats[seat].Gunner = gunner;
                Changed();
                return null;
            }
        }

        /// <summary>READY before the series (the host then starts), and in the shop (closes it early once everyone is).</summary>
        public string SetReady(Connection c, bool ready)
        {
            lock (_lock)
            {
                if (_state == 1 && _phase != SalvoRoomPhase.Shop) return "READY works before the series and in the shop";
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a seat first";
                _seats[seat].Ready = ready;
                Changed();
                if (_state == 1) Broadcast();
                return null;
            }
        }

        public string UpdateConfig(Connection c, RoomConfig config)
        {
            lock (_lock)
            {
                if (c.User == null || c.User.Id != _hostUserId) return "only the host can change the room";
                if (config.Mode != GameMode.Salvo) return "the game is chosen when the room is made";
                if (_state != 0) return "wait for the series to end";
                for (int i = config.Robots; i < _seats.Length; i++) _seats[i].Clear();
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
                if (_state != 0) return "the series already started";
                Seat[] used = _seats.Take(_config.Robots).ToArray();
                if (!used.Any(s => s.UserId != null)) return "take a seat first";
                if (used.Any(s => s.UserId != null && !s.Ready)) return "waiting for everyone to be ready";
                BeginSeries();
                return null;
            }
        }

        /// <summary>Under the lock: the series from the seats as they are; the loop runs it.</summary>
        private void BeginSeries()
        {
            int n = _config.Robots;
            var players = new SalvoPlayer[n];
            _owners = new string[n]; _gunners = new string[n];
            (string Sample, string Title)[] dealt = SalvoSampleGunners.Deal(_seats.Take(n).Count(s => s.UserId == null), _rng);
            int computers = 0;
            for (int i = 0; i < n; i++)
            {
                Seat s = _seats[i];
                int team = _config.Teams ? i % 2 : -1;
                if (s.UserId != null)
                {
                    SalvoGunnerPersonality p = Personality(s.Gunner) ?? SalvoGunners.All[_rng.Next(SalvoGunners.All.Length)];
                    players[i] = new SalvoPlayer { Name = s.Name, Team = team, Personality = p };
                    _owners[i] = s.UserId; _gunners[i] = SalvoGunners.Key(p);
                }
                else
                {
                    (string sample, string title) = dealt[computers++];
                    players[i] = new SalvoPlayer { Name = title, Team = team, Gunner = SalvoSampleGunners.Make(sample, (SalvoSkill)_config.Skill) };
                    _gunners[i] = sample;
                }
            }
            var cfg = new SalvoConfig
            {
                BestOf = _config.BestOf, ShotClockSeconds = _lobby.SalvoClockSeconds, TranslationGraceSeconds = _lobby.SalvoGraceSeconds,
            };
            cfg.OrdersInSeconds /= Math.Max(1f, _config.Speed); // fast only on test servers
            _series = new SalvoSeries(cfg, _rng.Next(), players);
            _crew = new SalvoCrew(_series, new RoomGunner(this), () => Now);
            _crew.Answered += Answered;
            _skip = false; _allIn = false;
            _roundInfo = null;
            _volleys.Clear();
            _lastWinner = -2; _lastReason = ""; _lastWinnerName = "";
            foreach (Seat s in _seats) s.Ready = false;
            _state = 1;
            int id = ++_seriesId;
            _log.LogInformation("Room {Id}: SALVO series starts, best of {BestOf}, {Players} cannons ({Humans} players)", Id, cfg.BestOf, n, _owners.Count(o => o != null));
            Changed();
            _ = Task.Run(() => RunSeries(id));
        }

        private bool Stale(int id) => id != _seriesId || _closed;

        /// <summary>Polls a condition under the lock until it holds; false if the series was replaced or the room closed.</summary>
        private async Task<bool> WaitUntil(int id, Func<bool> done)
        {
            while (true)
            {
                lock (_lock)
                {
                    if (Stale(id)) return false;
                    if (done()) return true;
                }
                await Task.Delay(40);
            }
        }

        /// <summary>
        /// The wait while a volley flies, scaled by the room's speed (fast only on test servers); cut short when the players
        /// ask for the result and there's more to play. False if the series went stale.
        /// </summary>
        private Task<bool> Pause(int id, float seconds)
        {
            float until = Now + seconds / Math.Max(1f, _config.Speed);
            return WaitUntil(id, () => Now >= until || (_skip && _series.Phase == SalvoSeriesPhase.Playing));
        }

        /// <summary>True when every seated, connected player is READY (or nobody is connected).</summary>
        private bool AllReady() => _owners.Where(o => o != null && IsConnected(o)).All(o => SeatOf(o) is int s && s >= 0 && _seats[s].Ready);

        /// <summary>A player who isn't here: the volley doesn't wait for their order.</summary>
        private bool Away(int cannon) => !IsConnected(_owners[cannon]);

        /// <summary>Under the lock, while the clock runs: time to fire? Tells everyone when the last order comes in (or is taken back).</summary>
        private bool ReadyToFire()
        {
            bool ready = _crew.ReadyToFire(Away), allIn = _crew.AllIn(Away);
            if (!ready && allIn != _allIn) { _allIn = allIn; Broadcast(); }
            return ready;
        }

        /// <summary>Some player still able to speak: a standing cannon whose player is here.</summary>
        private bool AnyoneToOrder()
        {
            for (int i = 0; i < _owners.Length; i++)
                if (_owners[i] != null && _series.Match.Cannons[i].Alive && IsConnected(_owners[i])) return true;
            return false;
        }

        private async Task RunSeries(int id)
        {
            try
            {
                while (true)
                {
                    // The shop.
                    lock (_lock)
                    {
                        if (Stale(id)) return;
                        _series.RunComputerShopping();
                        foreach (Seat s in _seats) s.Ready = false;
                        _phase = SalvoRoomPhase.Shop;
                        _shopEnds = Now + _lobby.SalvoShopSeconds;
                        Changed();
                        Broadcast();
                    }
                    if (!await WaitUntil(id, () => Now >= _shopEnds || AllReady())) return;

                    // The round.
                    lock (_lock)
                    {
                        if (Stale(id)) return;
                        foreach (Seat s in _seats) s.Ready = false;
                        _skip = false;
                        _series.StartRound();
                        _roundInfo = new SalvoRoundStartInfo { Round = _series.Round, BestOf = _series.Config.BestOf, Seed = _series.RoundSeed, Setups = _series.RoundSetups.ToArray() };
                        _volleys.Clear();
                        byte[] msg = SalvoCodec.Round(_roundInfo);
                        foreach (Connection c in _members) c.Send(msg);
                        Changed();
                    }
                    while (true)
                    {
                        bool wait;
                        lock (_lock)
                        {
                            if (Stale(id)) return;
                            _crew.OpenVolley();
                            _allIn = false;
                            _phase = SalvoRoomPhase.Clock;
                            // No one here to speak (everyone out or gone): the volley fires without the clock.
                            wait = AnyoneToOrder();
                            if (!_skip) Broadcast();
                        }
                        if (wait)
                        {
                            // If the last player able to speak leaves, the computers don't wait for the clock either.
                            bool fire = false;
                            if (!await WaitUntil(id, () => (fire = ReadyToFire() || !AnyoneToOrder()) || Now >= _crew.Desk.ClockEndsAt)) return;
                            if (!fire)
                            {
                                lock (_lock) Broadcast(); // the grace (if anyone's translation is still out)
                                if (!await WaitUntil(id, () => _crew.ReadyToFire(Away))) return;
                            }
                        }
                        float flight;
                        lock (_lock)
                        {
                            if (Stale(id)) return;
                            flight = FireVolley();
                            // The round's result gets its moment before the shop.
                            if (_series.Phase != SalvoSeriesPhase.Playing) flight += _series.Config.RoundOverSeconds;
                            if (!_skip || _series.Phase != SalvoSeriesPhase.Playing) Broadcast();
                        }
                        if (!await Pause(id, flight + _lobby.SalvoAfterVolleySeconds)) return;
                        lock (_lock) if (_series.Phase != SalvoSeriesPhase.Playing) break;
                    }
                    lock (_lock)
                    {
                        if (Stale(id)) return;
                        if (_series.Over) { EndSeries(null); return; }
                    }
                }
            }
            catch (Exception e)
            {
                _log.LogError(e, "Room {Id}: the SALVO series failed", Id);
                lock (_lock) if (!Stale(id)) EndSeries("the series stopped on a server error");
            }
        }

        /// <summary>Under the lock: closes the desk, plays the volley at once, and sends it to everyone. Returns its flight time.</summary>
        private float FireVolley()
        {
            SalvoOrder[] human = _crew.CloseVolley();
            SalvoMatch m = _series.Match;
            int round = _series.Round, turn = m.Turn, t0 = m.Tick;
            _series.BeginVolley(human);
            while (!_series.VolleyDone) _series.Step();
            int n = _series.Players.Count;
            IReadOnlyList<SalvoOrder> orders = _series.LastOrders;
            var v = new SalvoVolleyInfo
            {
                Round = round, Turn = turn, Ticks = m.Tick - t0, HashAfter = m.StateHash(),
                Orders = Enumerable.Range(0, n).Select(i => i < orders.Count ? orders[i] : SalvoOrder.Skip).ToArray(),
                Outcomes = new byte[n], Words = new string[n], Replies = new string[n],
            };
            for (int i = 0; i < n; i++)
            {
                SalvoDeskResult r = _crew.LastResults?[i];
                if (r == null) { v.Outcomes[i] = SalvoOutcomes.Computer; v.Words[i] = ""; v.Replies[i] = ""; continue; }
                v.Outcomes[i] = (byte)r.Outcome;
                v.Words[i] = r.Outcome == SalvoDeskOutcome.Silent ? "" : _crew.Members[i].Said;
                v.Replies[i] = r.Translation != null && r.Translation.Ok ? r.Translation.Reply ?? "" : "";
            }
            _volleys.Add(v);
            _phase = SalvoRoomPhase.Flying;
            byte[] msg = SalvoCodec.Volley(v);
            foreach (Connection c in _members) c.Send(msg);
            return v.Ticks * m.Config.TickSeconds;
        }

        /// <summary>Under the lock: the series is over (or stopped); the room waits for a new START.</summary>
        private void EndSeries(string error)
        {
            _state = 0;
            _phase = SalvoRoomPhase.Over;
            foreach (Seat s in _seats) s.Ready = false;
            if (error != null) { _lastWinner = -1; _lastReason = error; _lastWinnerName = ""; }
            else
            {
                int w = _series.WinnerTeam;
                _lastWinner = w;
                _lastReason = w < 0 ? "drawn series" : "won the series";
                _lastWinnerName = w < 0 ? "" : string.Join(" & ", _series.Players.Where(p => (p.Team < 0 ? p.Index : p.Team) == w).Select(p => p.Name));
            }
            _log.LogInformation("Room {Id}: SALVO series over ({Reason} {Winner})", Id, _lastReason, _lastWinnerName);
            Changed();
            Broadcast();
        }

        // ------------------------------------------------------------------ in play

        /// <summary>Under the lock: the cannon this player commands in the running round, or an error.</summary>
        private string PlayerCannon(Connection c, string what, out string uid, out int cannon)
        {
            uid = c.User?.Id; cannon = -1;
            if (uid == null) return $"sign in to {what}";
            if (_state != 1 || _series == null || _series.Phase != SalvoSeriesPhase.Playing) return $"{what} works during a round";
            cannon = Array.IndexOf(_owners, uid);
            if (cannon < 0) return $"only players can {what}";
            if (!_series.Match.Cannons[cannon].Alive) return "your cannon is out of this round";
            return null;
        }

        /// <summary>Words for the player's gunner, during the shot clock. The answer comes back to them alone (SalvoRadio).</summary>
        public string Order(Connection c, string words)
        {
            words = (words ?? "").Trim();
            lock (_lock)
            {
                string bad = PlayerCannon(c, "give orders", out string uid, out int cannon);
                if (bad != null) return bad;
                if (words.Length == 0) return "say something first";
                if (words.Length > Room.MaxOrderChars) return $"orders are {Room.MaxOrderChars} characters at most";
                if (_phase != SalvoRoomPhase.Clock || !_crew.Desk.CanSubmit(cannon, Now)) return "the shot clock ran out: wait for the next volley";
                // The daily budget comes before the player's hourly count, so a refusal here doesn't use one up.
                string who = WhoIs(uid);
                if (!_lobby.Spend.TryBegin(SpendTracker.Gunner, who, out decimal held)) return SpendTracker.UsedUp;
                if (!_lobby.GunnerOrders.TryTake(uid, out _, out int minutes))
                {
                    _lobby.Spend.Cancel(held);
                    return $"out of gunner orders this hour, back in {minutes} min";
                }
                _log.LogInformation("Room {Id}: {User} tells the gunner \"{Words}\"", Id, who, HostInfo.Clip(words));
                // SayAsync reaches the translator before its first await, so RoomGunner picks up the claim on this thread.
                _claim = new Claim { Held = held, Who = who };
                _ = _crew.SayAsync(cannon, words);
                if (_claim != null)
                {
                    _lobby.Spend.Cancel(held);
                    _claim = null;
                    return "the shot clock ran out: wait for the next volley";
                }
                Broadcast();
                return null;
            }
        }

        /// <summary>The player started or stopped typing or talking (no reply: it's sent as they go).</summary>
        public void SalvoHold(Connection c, bool on)
        {
            lock (_lock)
                if (PlayerCannon(c, "hold the volley", out _, out int cannon) == null) _crew.Desk.Hold(cannon, on);
        }

        /// <summary>With every player's cannon out, any of them can ask for the round's result: the computers' volleys play at once.</summary>
        public string SalvoSkip(Connection c)
        {
            lock (_lock)
            {
                if (_state != 1 || _series == null || _series.Phase != SalvoSeriesPhase.Playing) return "there's no round to skip";
                if (c.User == null || Array.IndexOf(_owners, c.User.Id) < 0) return "only players can skip to the result";
                if (AnyoneToOrder()) return "someone is still in it: the round plays on";
                _skip = true;
                return null;
            }
        }

        /// <summary>The weapon or item for the player's next shot (hidden from the others until the volley fires).</summary>
        public string SalvoPickItem(Connection c, SalvoItem item)
        {
            lock (_lock)
            {
                string bad = PlayerCannon(c, "pick a weapon", out string uid, out int cannon);
                if (bad != null) return bad;
                if (!SalvoItems.IsOrderable(item)) return "that can't be fired or used";
                if (_series.Match.Cannons[cannon].Count(item) <= 0) return "you have none of those left";
                _crew.PickItem(cannon, item);
                Broadcast(); // an item that needs no words counts as the order, and everyone sees who has ordered
                return null;
            }
        }

        public string SalvoBuy(Connection c, SalvoItem item)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (uid == null) return "sign in to shop";
                if (_state != 1 || _phase != SalvoRoomPhase.Shop || _series.Phase != SalvoSeriesPhase.Shop) return "the shop is open between rounds";
                int player = Array.IndexOf(_owners, uid);
                if (player < 0) return "only players can shop";
                int price = _series.Config.Price(item);
                if (price <= 0) return "that's not for sale";
                if (_series.Players[player].Money < price) return "not enough money";
                if (!_series.Buy(player, item)) return "you can't carry more of that";
                Broadcast();
                return null;
            }
        }

        /// <summary>A gunner's answer that counts: radioed to the player who spoke, and their panel shows the new aim.</summary>
        private void Answered(int player, string words, SalvoTranslation t)
        {
            string uid = player < _owners.Length ? _owners[player] : null;
            if (uid == null) return;
            var info = new SalvoRadioInfo
            {
                Ok = t.Ok, Words = words ?? "", Reply = t.Reply ?? "", Error = t.Ok ? "" : (t.Error ?? "the gunner didn't answer"),
                Angle = Math.Clamp(t.Aim.Angle, 0f, 180f), Power = Math.Clamp(t.Aim.Power, 0f, 100f), Milliseconds = (int)t.Milliseconds,
                OrdersLeft = _lobby.GunnerOrders.Left(uid),
            };
            lock (_lock)
            {
                SendTo(uid, SalvoCodec.Radio(info));
                SendTo(uid, SalvoCodec.State(SalvoStateFor(uid)));
            }
        }

        /// <summary>
        /// The crew's translator for this room: the lobby's gunner service (Claude, or the fake), with the call's cost
        /// settled against the daily budget.
        /// </summary>
        private sealed class RoomGunner : ISalvoTranslator
        {
            private readonly SalvoRoom _room;
            public RoomGunner(SalvoRoom room) { _room = room; }

            public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
            {
                // Still on Order's thread, under the room's lock: take the claim before awaiting.
                Claim claim = _room._claim;
                _room._claim = null;
                var clock = Stopwatch.StartNew();
                SalvoTranslation t;
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(20));
                    t = await _room._lobby.Gunners.TranslateAsync(req, cts.Token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    _room._log.LogWarning(e, "Gunner translation failed in room {Id}", _room.Id);
                    t = null;
                }
                t ??= SalvoTranslation.Failed("the gunner didn't answer");
                if (claim != null)
                    _room._lobby.Spend.Finish(SpendTracker.Gunner, claim.Held, t.Model ?? AiPricing.FallbackModel, t.InputTokens, t.OutputTokens,
                        t.CacheReadTokens, t.CacheWriteTokens, claim.Who, _room.Id, clock.ElapsedMilliseconds, t.Ok);
                return t;
            }
        }

        // ------------------------------------------------------------------ the arena's features

        public string VoteRematch(Connection c, bool yes) => "SALVO rooms go again with READY and START";
        public string SlowMo(Connection c, bool on) => NotHere;
        public string PressButton(Connection c, OrderButton b) => NotHere;
        public string UseAbility(Connection c) => NotHere;
        public string PickAbility(Connection c, AbilityType a) => NotHere;
        public string CoachNote(Connection c, string note) => NotHere;
        public string CancelCoach(Connection c) => NotHere;
    }
}
