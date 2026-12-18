using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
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
    /// Series and code coaching (phase 5): the host picks best of 1/3/5/7; between rounds a coaching break (150 s, or until
    /// every seated, connected player is READY) lets each player send coaching notes for their seat's bot, rewritten on the
    /// server; rewrites still running when the break ends get up to 60 s more. A finished rewrite saves a new version to the
    /// player's library and fights from the next round. Seats are locked from series start to series end. After each round,
    /// the code changes that fought in it are revealed to the room.
    /// </summary>
    public sealed class Room : IGameRoom
    {
        public const int TicksPerFrame = 3;
        private const int MaxSeats = 4;
        public const float SlowMoFactor = 0.25f;
        public const float SlowMoBudget = 10f;
        public const int MaxOrderChars = 160;

        private sealed class Seat
        {
            public string UserId, Name = "", Bot = "", BotName = "";
            /// <summary>The seat's one-shot ability; kept through a series and rematches, like the bot.</summary>
            public AbilityType Ability;
            public bool Ready;
            /// <summary>Voted REMATCH after the last match or series.</summary>
            public bool Rematch;
            // This seat's rewrite (series breaks). CoachJob changes whenever a rewrite starts or is cancelled, so a late
            // answer for an old one is recognised and ignored.
            public CoachPhase Coach;
            public string CoachNote = "", CoachProgress = "", CoachError = "";
            public BotEntry CoachNewBot;
            public DateTime CoachStarted;
            public float CoachSeconds;
            public int CoachJob;
            public CancellationTokenSource CoachCts;
            /// <summary>A rewrite that finished during a round: it fights from the round after.</summary>
            public string PendingBot, PendingBotName;

            public void Clear()
            {
                UserId = null; Name = ""; Bot = ""; BotName = ""; Ability = AbilityType.None; Ready = false; Rematch = false; PendingBot = null; PendingBotName = null;
                ResetCoach();
            }

            /// <summary>
            /// Forgets the seat's rewrite. One still running is not stopped: it counted against the player's limit, so it
            /// finishes on its own and saves to their library (it just no longer belongs to this seat).
            /// </summary>
            public void ResetCoach()
            {
                if (Coach == CoachPhase.Rewriting) CoachJob++;
                Coach = CoachPhase.None; CoachNote = ""; CoachProgress = ""; CoachError = ""; CoachNewBot = null; CoachSeconds = 0f; CoachCts = null;
            }
        }

        private readonly object _lock = new object();
        private readonly List<Connection> _members = new List<Connection>();
        private readonly Seat[] _seats = Enumerable.Range(0, MaxSeats).Select(_ => new Seat()).ToArray();
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private readonly Random _rng = new Random();
        private RoomConfig _config;
        private string _hostUserId;
        private byte _state; // 0 waiting, 1 playing, 2 series break (coaching)
        private Match _match;
        private MatchStartInfo _start;
        private int _lastWinner = -2;
        private string _lastReason = "", _lastWinnerName = "";
        private bool _closed;

        // The series: rounds, wins, the break clock. _seriesId changes with each series (and when the room closes) so a
        // stale break timer stops.
        private int _seriesId;
        private int _seriesBestOf = 1, _round;
        private SeriesPhase _phase;
        private int[] _wins = Array.Empty<int>();
        private readonly List<int> _roundWinners = new List<int>();
        private int _seriesWinner = -1;
        private DateTime _phaseEnds;
        private string[] _aiBots = new string[MaxSeats];
        private string[] _roundBots, _prevRoundBots;
        // The last round from each seat's point of view, for coaching in the break. Kept as text rather than the match
        // itself, so nothing holds on to the match's bots once it is over and their assemblies can be unloaded.
        private string[] _lastSummaries;
        // The library bot assemblies loaded for the running match; unloaded when it ends.
        private BotLoads _botLoads;
        // For people who join or come back between rounds or after the series: the last round's code reveal (null when
        // nothing changed) and its orders.
        private RoundRevealInfo _lastReveal;
        private List<OrderLogEntry> _lastOrders;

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

        /// <summary>The room as <paramref name="viewer"/> sees it: a seat's ability shows only to that seat's own player.</summary>
        private RoomStateInfo State(string viewer) => new RoomStateInfo
        {
            Id = Id, Config = _config.Clone(), State = _state, HostUserId = _hostUserId, Watchers = WatcherCount(),
            Seats = _seats.Take(_config.Robots).Select(s => new SeatInfo
            {
                UserId = s.UserId, Name = s.Name, Bot = s.Bot, BotName = s.BotName, Coach = s.Coach, Rematch = s.Rematch, Ready = s.Ready, Connected = IsConnected(s.UserId),
                Ability = viewer != null && s.UserId == viewer ? s.Ability : AbilityType.None,
            }).ToArray(),
            LastWinner = _lastWinner, LastReason = _lastReason, LastWinnerName = _lastWinnerName,
            Series = new SeriesInfo
            {
                BestOf = _phase == SeriesPhase.None ? _config.BestOf : _seriesBestOf, Round = _round, Phase = _phase,
                SecondsLeft = _phase == SeriesPhase.Break || _phase == SeriesPhase.Late ? (float)Math.Max(0, (_phaseEnds - DateTime.UtcNow).TotalSeconds) : 0f,
                Wins = _wins.ToArray(), RoundWinners = _roundWinners.ToArray(), Winner = _seriesWinner,
            },
        };

        /// <summary>True from series start to series end: seats and bots are locked.</summary>
        private bool InSeries => _state != 0;

        private string Locked() => _state == 2 || _seriesBestOf > 1 ? "seats are locked until the series ends" : "wait for this match to end";

        private static string SampleName(string bot) => MatchSetup.SampleNames.FirstOrDefault(n => string.Equals(n, bot, StringComparison.OrdinalIgnoreCase)) ?? bot;

        /// <summary>Everyone gets the room state, each with only their own seat's ability shown.</summary>
        private void Changed()
        {
            lock (_lock) foreach (Connection c in _members) c.Send(Codec.RoomState(State(c.User?.Id)));
        }

        /// <summary>The match start as <paramref name="viewer"/> may see it: other players' abilities read None until fired.</summary>
        private static MatchStartInfo StartFor(MatchStartInfo start, string viewer)
        {
            var s = start.Settings.Clone();
            if (s.Abilities != null)
                for (int i = 0; i < s.Abilities.Length; i++)
                    if (viewer == null || i >= start.Owners.Length || start.Owners[i] != viewer) s.Abilities[i] = AbilityType.None;
            return new MatchStartInfo { RoomId = start.RoomId, Settings = s, Names = start.Names, Chassis = start.Chassis, Teams = start.Teams, Owners = start.Owners };
        }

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
                    c.Send(Codec.MatchStart(StartFor(_start, c.User?.Id))); // joining mid-match: frames follow from here
                    SendStatus(c);
                    c.Send(Codec.SlowMoState(SlowMoNow()));
                    // A player back at their robot: the orders in force, read on the match thread.
                    int robot = c.User == null ? -1 : Array.IndexOf(_start.Owners, c.User.Id);
                    if (robot >= 0)
                    {
                        Match sentFor = _match;
                        _loopWork.Enqueue(m => { if (m == sentFor) c.Send(Codec.OrdersState(OrdersOf(m, robot))); });
                    }
                }
                // Joining in a break or after a series: what the last round revealed.
                if (_state == 2 || (_state == 0 && _phase == SeriesPhase.Over))
                {
                    if (_lastReveal != null) c.Send(Codec.RoundReveal(_lastReveal));
                    if (_lastOrders != null) c.Send(Codec.MatchOrders(_lastOrders));
                }
                // A player coming back to their seat: their rewrite as it stands (running, or finished while they were away).
                int mine = SeatOf(c.User?.Id);
                if (mine >= 0 && (_state == 2 || (_state == 1 && _seats[mine].Coach != CoachPhase.None)))
                    c.Send(Codec.CoachStatus(CoachStatusOf(_seats[mine], c.User.Id)));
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
                bool rematch = _members.Count > 0 && TryRematch(); // the ones left may now be a majority
                close = _members.Count == 0 && _state != 1; // a running match closes the room when it ends
                if (!close && !rematch) Changed();
                if (close) { _closed = true; _seriesId++; }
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
                if (_state != 0) return Locked();
                if (seat < 0 || seat >= _config.Robots) return "no such seat";
                if (_seats[seat].UserId == c.User.Id) return null;
                if (_seats[seat].UserId != null) return "that seat is taken";
                int old = SeatOf(c.User.Id);
                string bot = old >= 0 ? _seats[old].Bot : "", botName = old >= 0 ? _seats[old].BotName : "";
                AbilityType ability = old >= 0 ? _seats[old].Ability : AbilityType.None;
                if (old >= 0) _seats[old].Clear();
                _seats[seat].UserId = c.User.Id; _seats[seat].Name = c.User.Name; _seats[seat].Bot = bot; _seats[seat].BotName = botName; _seats[seat].Ready = false;
                _seats[seat].Ability = ability;
                Changed();
                return null;
            }
        }

        public string LeaveSeat(Connection c)
        {
            lock (_lock)
            {
                if (_state != 0) return Locked();
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "you're not in a seat";
                _seats[seat].Clear();
                if (!TryRematch()) Changed();
                return null;
            }
        }

        public string PickBot(Connection c, string bot)
        {
            lock (_lock)
            {
                if (_state != 0) return Locked();
                int seat = SeatOf(c.User?.Id);
                if (seat < 0) return "take a seat first";
                bot ??= "";
                string name;
                if (OnlineCoaching.IsLibrary(bot))
                {
                    LibraryBot mine = _lobby.Library.Get(c.User.Id, bot);
                    if (mine == null) return "that bot isn't in your library";
                    bot = OnlineCoaching.LibraryPrefix + mine.Id; name = mine.Name;
                }
                else if (bot.Length > 0)
                {
                    if (MatchSetup.MakeSample(bot) == null) return $"unknown bot '{bot}'";
                    name = SampleName(bot);
                }
                else name = "";
                _seats[seat].Bot = bot; _seats[seat].BotName = name;
                Changed();
                return null;
            }
        }

        /// <summary>
        /// The seat's one-shot ability for the coming match: while the room waits or in a series break (it then holds for
        /// the rest of the series and rematches). Only that player sees the pick until the ability is fired.
        /// </summary>
        public string PickAbility(Connection c, AbilityType a)
        {
            lock (_lock)
            {
                if (c.User == null) return "sign in to pick an ability";
                int seat = SeatOf(c.User.Id);
                if (seat < 0) return "take a seat first";
                if (_state == 1) return "pick your ability before the match or in the break";
                if (!OrderButtons.IsValid(a)) return "unknown ability";
                _seats[seat].Ability = a;
                Changed();
                return null;
            }
        }

        public string SetReady(Connection c, bool ready)
        {
            lock (_lock)
            {
                if (_state == 1) return "wait for this match to end";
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
                if (config.Mode != GameMode.Arena) return "the game is chosen when the room is made";
                if (_state != 0) return Locked();
                for (int i = config.Robots; i < MaxSeats; i++) _seats[i].Clear(); // people in removed seats become watchers
                foreach (Seat s in _seats) { s.Ready = false; s.Rematch = false; }  // new rules: everyone confirms again
                _config = config.Clone();
                ClearSeries();
                Changed();
                return null;
            }
        }

        /// <summary>Starts the match (a series of BestOf rounds): host only, once every seated person is ready.</summary>
        public string Start(Connection c)
        {
            lock (_lock)
            {
                if (c.User == null || c.User.Id != _hostUserId) return "only the host can start";
                if (_state != 0) return "the match already started";
                Seat[] used = _seats.Take(_config.Robots).ToArray();
                if (!used.Any(s => s.UserId != null)) return "take a seat first";
                if (used.Any(s => s.UserId != null && !s.Ready)) return "waiting for everyone to be ready";
                return BeginSeries();
            }
        }

        /// <summary>Under the lock: a new series from the seats and settings as they are (the host's START, or a rematch).</summary>
        private string BeginSeries()
        {
            Seat[] used = _seats.Take(_config.Robots).ToArray();
            foreach (Seat s in _seats) s.Rematch = false;
            foreach (Seat s in used)
                if (OnlineCoaching.IsLibrary(s.Bot) && _lobby.Library.Get(s.UserId, s.Bot) == null) { s.Bot = ""; s.BotName = ""; }

            // AI seats keep one sample bot through the series; with more than one round, a player who chose "random" gets
            // one sample for the whole series too (it's the bot they coach).
            ClearSeries();
            _seriesId++;
            _seriesBestOf = _config.BestOf;
            _round = 1;
            _wins = new int[_config.Teams ? 2 : _config.Robots];
            for (int i = 0; i < used.Length; i++)
            {
                _aiBots[i] = MatchSetup.RandomSample(_rng);
                if (_seriesBestOf > 1 && used[i].UserId != null && used[i].Bot.Length == 0) { used[i].Bot = _aiBots[i]; used[i].BotName = _aiBots[i]; }
            }
            string error = StartRound();
            if (error != null) ClearSeries();
            return error;
        }

        /// <summary>
        /// REMATCH (designer 2026-12-16): after a match or series, each seated player can vote to go again with the same
        /// settings. No host START or READY is needed: it starts once more than half of the seated players have voted yes.
        /// Players who didn't are moved to watching and their seats go to AI bots.
        /// </summary>
        public string VoteRematch(Connection c, bool yes)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                if (uid == null) return "sign in to vote for a rematch";
                if (_state != 0) return Locked();
                int seat = SeatOf(uid);
                if (seat < 0) return "only seated players can vote for a rematch";
                if (_lastWinner == -2) return "play a match first";
                _seats[seat].Rematch = yes;
                if (!TryRematch()) Changed();
                return null;
            }
        }

        /// <summary>Under the lock: starts the rematch if most seated players have voted for it. True when it started (or tried to).</summary>
        private bool TryRematch()
        {
            if (_state != 0 || _lastWinner == -2) return false;
            Seat[] people = _seats.Take(_config.Robots).Where(s => s.UserId != null).ToArray();
            int yes = people.Count(s => s.Rematch);
            if (yes == 0 || yes * 2 <= people.Length) return false;
            foreach (Seat s in people) if (!s.Rematch) s.Clear(); // to watching; the seat becomes an AI seat
            _log.LogInformation("Room {Id}: rematch voted by {Yes} of {People}", Id, yes, people.Length);
            string error = BeginSeries();
            if (error != null) { Broadcast(Codec.Error(error)); Changed(); }
            return true;
        }

        /// <summary>Back to no series (a new one starting, or the rules changed after one ended).</summary>
        private void ClearSeries()
        {
            _phase = SeriesPhase.None; _round = 0; _seriesBestOf = _config.BestOf; _wins = Array.Empty<int>(); _roundWinners.Clear(); _seriesWinner = -1;
            _roundBots = null; _prevRoundBots = null; _lastSummaries = null; _lastReveal = null; _lastOrders = null;
        }

        /// <summary>Under the lock: builds this round's match from the seats and starts it running.</summary>
        private string StartRound()
        {
            Seat[] used = _seats.Take(_config.Robots).ToArray();
            var bots = new string[used.Length];
            var names = new string[used.Length];
            var owners = new string[used.Length];
            var abilities = new AbilityType[used.Length];
            var cpu = new bool[used.Length];
            for (int i = 0; i < used.Length; i++)
            {
                bool human = used[i].UserId != null;
                // Seats without a person get a CPU coach, which picks their ability in the match (designer 2026-12-16).
                abilities[i] = human ? used[i].Ability : AbilityType.None;
                cpu[i] = !human;
                bots[i] = human && used[i].Bot.Length > 0 ? used[i].Bot : human ? MatchSetup.RandomSample(_rng) : _aiBots[i];
                names[i] = human ? used[i].Name : bots[i];
                owners[i] = used[i].UserId;
                if (used[i].Coach != CoachPhase.Rewriting) used[i].ResetCoach();
            }
            MatchSettings settings = MatchSetup.FromRoom(_config, bots, _rng, abilities, cpu);
            var loads = new BotLoads();
            try { _match = MatchSetup.Build(settings, names, id => _lobby.Library.CreateBot(id, loads)); }
            catch (Exception e)
            {
                loads.Unload();
                _log.LogError(e, "Room {Id} couldn't build its match", Id);
                return "a bot couldn't be loaded";
            }
            _botLoads = loads;
            _start = new MatchStartInfo
            {
                RoomId = Id, Settings = settings, Names = names, Owners = owners,
                Chassis = _match.Robots.Select(r => r.Chassis).ToArray(), Teams = _match.Robots.Select(r => r.Team).ToArray(),
            };
            _roundBots = bots;
            _state = 1;
            _phase = SeriesPhase.Playing;
            _slowLeft.Clear();
            _slowHolders.Clear();
            Array.Clear(_orderBusy, 0, _orderBusy.Length);
            _orderLog.Clear();
            while (_loopWork.TryDequeue(out _)) { }
            foreach (string uid in owners) if (uid != null) _slowLeft[uid] = SlowMoBudget;
            Changed();
            foreach (Connection m in _members) m.Send(Codec.MatchStart(StartFor(_start, m.User?.Id)));
            BroadcastFrame(Frame.Capture(_match, 0), _start);
            foreach (Connection m in _members) SendStatus(m);
            _log.LogInformation("Room {Id} started round {Round}/{BestOf}: {Bots}, arena {Arena}, seed {Seed}", Id, _round, _seriesBestOf,
                string.Join(", ", bots), settings.Arena, settings.Seed);
            _ = Task.Run(RunLoop);
            return null;
        }

        // ------------------------------------------------------------------ the match

        private async Task RunLoop()
        {
            Match m = _match;
            MatchStartInfo start = _start;
            BotLoads loads = _botLoads;
            float speed = _start.Settings.Speed;
            int sentEvents = m.Events.Count;
            double dt = m.Config.Dt;
            var clock = Stopwatch.StartNew();
            double lastReal = 0, simTime = 0, nextStatus = 0;
            var zoneLog = new ZoneLog(_log, Id, t => string.Join(" + ", m.Robots.Where(r => r.Team == t).Select(r => r.Name)));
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
                        zoneLog.Step(m);
                        if (m.Tick % TicksPerFrame == 0 || m.IsOver)
                        {
                            Frame f = Frame.Capture(m, sentEvents);
                            sentEvents = m.Events.Count;
                            BroadcastFrame(f, start);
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
                    // The reveal: every robot's ability pick (used or not), then every order, press and ability use.
                    _lastOrders = new List<OrderLogEntry>();
                    for (int i = 0; i < m.Robots.Count; i++)
                        if (m.AbilityOf(i) != AbilityType.None)
                            _lastOrders.Add(new OrderLogEntry
                            {
                                Robot = i, Player = _start.Names[i], Kind = OrderLogKind.AbilityPick, Code = (int)m.AbilityOf(i),
                                Words = OrderButtons.AbilityLabel(m.AbilityOf(i)), Summary = m.AbilityUsed(i) ? "used" : "not used",
                            });
                    _lastOrders.AddRange(_orderLog);
                    Broadcast(Codec.MatchOrders(_lastOrders)); // the reveal: every order of the match, for everyone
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
                string arenaName = ArenaLayouts.All[_start.Settings.Arena].Name;
                _lastSummaries = new string[m.Robots.Count];
                for (int i = 0; i < _lastSummaries.Length; i++)
                {
                    if (_start.Owners[i] == null) continue; // only players coach
                    try { _lastSummaries[i] = MatchSummary.Build(m, i, arenaName); }
                    catch (Exception e) { _log.LogWarning(e, "Room {Id}: no match summary for robot {Robot}", Id, i); }
                }

                // The series: count the round, reveal the code changes that fought in it.
                int side = r?.Winner ?? -1;
                _roundWinners.Add(side);
                if (side >= 0 && side < _wins.Length) _wins[side]++;
                RoundRevealInfo reveal = Reveal();
                _lastReveal = reveal.Entries.Count > 0 ? reveal : null;
                if (_lastReveal != null) Broadcast(Codec.RoundReveal(reveal));
                _prevRoundBots = _roundBots;
                foreach (Seat s in _seats)
                {
                    s.Ready = false;
                    if (s.PendingBot != null) { s.Bot = s.PendingBot; s.BotName = s.PendingBotName ?? ""; s.PendingBot = null; s.PendingBotName = null; }
                }
                int majority = _seriesBestOf / 2 + 1;
                bool over = error != null || _wins.Any(w => w >= majority) || _round >= _seriesBestOf;
                _match = null; _start = null; _botLoads = null;
                close = _members.Count == 0;
                if (over || close)
                {
                    int best = _wins.Length == 0 ? 0 : _wins.Max();
                    _seriesWinner = _wins.Length > 0 && _wins.Count(w => w == best) == 1 && best > 0 ? Array.IndexOf(_wins, best) : -1;
                    _phase = SeriesPhase.Over;
                    _state = 0;
                    // Back to waiting: everyone confirms again, and seats of people who left open up.
                    foreach (Seat s in _seats)
                        if (s.UserId != null && !IsConnected(s.UserId)) s.Clear();
                    if (_hostUserId == null || !IsConnected(_hostUserId)) PickNewHost();
                }
                else
                {
                    // The coaching break before the next round.
                    _state = 2;
                    _phase = SeriesPhase.Break;
                    _round++;
                    _phaseEnds = DateTime.UtcNow.AddSeconds(_lobby.BreakSeconds);
                    foreach (Seat s in _seats.Take(_config.Robots))
                        if (s.UserId != null) SendTo(s.UserId, Codec.CoachStatus(CoachStatusOf(s, s.UserId)));
                    int series = _seriesId;
                    _ = Task.Run(() => BreakLoop(series));
                }
                if (close) { _closed = true; _seriesId++; } else Changed();
            }
            // The match is over and no longer referenced from here: its library bots can leave memory.
            loads?.Unload();
            if (close) _lobby.Close(this);
        }

        /// <summary>The break clock: ends the break on time or once everyone is ready, waits for late rewrites, starts the next round.</summary>
        private async Task BreakLoop(int series)
        {
            while (true)
            {
                await Task.Delay(100);
                lock (_lock)
                {
                    if (_closed || series != _seriesId || _state != 2) return;
                    DateTime now = DateTime.UtcNow;
                    bool rewriting = _seats.Take(_config.Robots).Any(s => s.Coach == CoachPhase.Rewriting);
                    bool startNow = false;
                    if (_phase == SeriesPhase.Break)
                    {
                        Seat[] people = _seats.Take(_config.Robots).Where(s => s.UserId != null && IsConnected(s.UserId)).ToArray();
                        if (now >= _phaseEnds || people.All(s => s.Ready))
                        {
                            if (rewriting)
                            {
                                _phase = SeriesPhase.Late;
                                _phaseEnds = now.AddSeconds(_lobby.LateSeconds);
                                Changed();
                            }
                            else startNow = true;
                        }
                    }
                    else if (_phase == SeriesPhase.Late) startNow = !rewriting || now >= _phaseEnds;
                    if (!startNow) continue;
                    string error = StartRound();
                    if (error != null)
                    {
                        Broadcast(Codec.Error(error));
                        _phase = SeriesPhase.Over; _state = 0;
                        foreach (Seat s in _seats) { s.Ready = false; if (s.UserId != null && !IsConnected(s.UserId)) s.Clear(); }
                        Changed();
                    }
                    return;
                }
            }
        }

        /// <summary>
        /// Sends a frame to everyone in the room, each as they may see it (designer 2026-12-16: choices stay hidden): order
        /// words blanked for all (Redact), and Frame.For per viewer's team, so a player's team gets its own mines, energy
        /// routing, mines left and private events (mine drops, energy switches), while other teams and watchers get only
        /// mines revealed to them (watchers: revealed to anyone). Encoded once per audience.
        /// </summary>
        private void BroadcastFrame(Frame f, MatchStartInfo start)
        {
            f = Redact(f);
            var byTeam = new Dictionary<int, byte[]>();
            lock (_lock)
                foreach (Connection c in _members)
                {
                    int team = ViewerTeam(start, c.User?.Id);
                    if (!byTeam.TryGetValue(team, out byte[] msg)) byTeam[team] = msg = Codec.FrameMessage(f.For(team, start?.Teams));
                    c.Send(msg);
                }
        }

        /// <summary>The team of the robot this user coaches in the match, or -1 (a watcher, or not signed in).</summary>
        private static int ViewerTeam(MatchStartInfo start, string uid)
        {
            if (start == null || uid == null) return -1;
            int robot = Array.IndexOf(start.Owners, uid);
            return robot < 0 || robot >= start.Teams.Length ? -1 : start.Teams[robot];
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

        /// <summary>A player for the log: name and account id.</summary>
        private string WhoIs(string uid) { lock (_lock) return $"{NameOf(uid)} ({uid})"; }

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
            // The server's daily AI budget comes before the player's own hourly count, so a refusal here doesn't use one up.
            string who = WhoIs(uid);
            if (!_lobby.Spend.TryBegin(SpendTracker.Order, who, out decimal held))
            {
                Free(robot);
                Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = SpendTracker.UsedUp });
                return;
            }
            if (!_lobby.Limiter.TryTake(uid, out _, out int minutes))
            {
                _lobby.Spend.Cancel(held);
                Free(robot);
                Reply(uid, new OrderReplyInfo { Robot = robot, Words = words, Error = $"out of orders this hour, back in {minutes} min" });
                return;
            }
            _log.LogInformation("Room {Id}: {User} orders \"{Words}\"", Id, who, HostInfo.Clip(words));
            Robot r = m.Robots[robot];
            string line = OrderKeys.RobotLine(r), situation = OrderKeys.Situation(m, robot);
            CoachOrders current = r.Orders;
            EnergyMode energy = r.EnergyMode;
            _ = Task.Run(async () =>
            {
                OrderOutcome o;
                var clock = Stopwatch.StartNew();
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    o = await _lobby.Orders.Translate(line, words, current, situation, cts.Token, energy);
                }
                catch (Exception e)
                {
                    _log.LogWarning(e, "Order translation failed in room {Id}", Id);
                    o = new OrderOutcome { Ok = false, Error = "the order couldn't be translated" };
                }
                _lobby.Spend.Finish(SpendTracker.Order, held, o.Model, o.InputTokens, o.OutputTokens, o.CacheReadTokens, o.CacheWriteTokens,
                    who, Id, clock.ElapsedMilliseconds, o.Ok);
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
                _orderLog.Add(new OrderLogEntry { Time = now.Time, Tick = now.Tick, Robot = robot, Player = NameOf(uid), Words = words, Summary = summary, Reply = o.Reply ?? "" });
            // Words that ask for a new energy routing switch it too, under its own cooldown (logged as that button, for the reveal and rebuilds).
            Robot rr = now.Robots[robot];
            if (o.Energy != null && o.Energy.Value != (rr.PendingEnergy ?? rr.EnergyMode))
            {
                OrderButton eb = OrderButtons.EnergyButton(o.Energy.Value);
                if (now.PressButton(robot, eb, out _))
                {
                    summary += " · ENERGY " + OrderButtons.EnergyLabel(o.Energy.Value);
                    lock (_lock)
                        _orderLog.Add(new OrderLogEntry { Time = now.Time, Tick = now.Tick, Robot = robot, Player = NameOf(uid), Words = OrderButtons.Label(eb), Summary = "ENERGY " + OrderButtons.EnergyLabel(o.Energy.Value), Kind = OrderLogKind.Button, Code = (int)eb });
                }
                else summary += " · ENERGY: " + now.LastRefusal(robot);
            }
            SendTo(uid, Codec.OrdersState(OrdersOf(now, robot)));
            Reply(uid, new OrderReplyInfo
            {
                Ok = true, Robot = robot, Words = words, Reply = o.Reply ?? "", Summary = summary, Cooldown = now.Config.OrderCooldownSeconds,
                Milliseconds = o.Milliseconds,
            });
        }

        // ------------------------------------------------------------------ order buttons and abilities (free, no AI)

        /// <summary>The robot's orders as the owner's mirror should hold them: pending ones count as given.</summary>
        private static OrdersStateInfo OrdersOf(Match m, int robot) => OrdersStateInfo.Of(m, robot);

        /// <summary>Under the lock: the robot the player coaches in the running match, or an error.</summary>
        private string PlayerRobot(Connection c, string what, out string uid, out int robot)
        {
            uid = c.User?.Id; robot = -1;
            if (uid == null) return $"sign in to {what}";
            if (_state != 1 || _start == null) return $"{what} works during a match";
            robot = Array.IndexOf(_start.Owners, uid);
            return robot < 0 ? $"only players can {what}" : null;
        }

        /// <summary>
        /// A button for the player's own robot: applied on the match thread through Match.PressButton (order fields share the
        /// order cooldown; energy and repair have their own; mines and the drone their own limits; no AI call, no hourly
        /// limit). Success: OrdersState to that player; refusal: OrderReply with the wait and Match.LastRefusal's reason.
        /// Logged for the reveal after the match (presses stay hidden from everyone else until then).
        /// </summary>
        public string PressButton(Connection c, OrderButton b)
        {
            string uid; int robot; Match sentFor;
            lock (_lock)
            {
                string bad = PlayerRobot(c, "press order buttons", out uid, out robot);
                if (bad != null) return bad;
                if (!OrderButtons.IsValid(b)) return "unknown button";
                sentFor = _match;
            }
            string label = OrderButtons.Label(b);
            _loopWork.Enqueue(m =>
            {
                if (m != sentFor || m.IsOver) { Reply(uid, new OrderReplyInfo { Robot = robot, Words = label, Error = "the match is over" }); return; }
                if (!m.PressButton(robot, b, out float wait))
                {
                    string why = m.LastRefusal(robot);
                    Reply(uid, new OrderReplyInfo { Robot = robot, Words = label, Cooldown = wait, Error = why.Length > 0 ? why : $"next order in {wait:0.0} s" });
                    return;
                }
                OrdersStateInfo state = OrdersOf(m, robot);
                ButtonKind kind = OrderButtons.KindOf(b);
                string summary = kind == ButtonKind.Energy ? "ENERGY " + OrderButtons.EnergyLabel(state.Energy)
                    : kind == ButtonKind.Mine ? $"MINE DROPPED ({state.MinesLeft} left)" : kind == ButtonKind.Drone ? "DRONE CALLED" : state.Orders.ToString();
                lock (_lock)
                    _orderLog.Add(new OrderLogEntry { Time = m.Time, Tick = m.Tick, Robot = robot, Player = NameOf(uid), Words = label, Summary = summary, Kind = OrderLogKind.Button, Code = (int)b });
                SendTo(uid, Codec.OrdersState(state));
            });
            return null;
        }

        /// <summary>Fires the player's robot's ability on the match thread. Everyone sees it fire through the frames; a refusal goes to the player as an error.</summary>
        public string UseAbility(Connection c)
        {
            string uid; int robot; Match sentFor;
            lock (_lock)
            {
                string bad = PlayerRobot(c, "use abilities", out uid, out robot);
                if (bad != null) return bad;
                sentFor = _match;
            }
            _loopWork.Enqueue(m =>
            {
                if (m != sentFor) { SendTo(uid, Codec.Error("the match is over")); return; }
                if (!m.UseAbility(robot, out string reason)) { SendTo(uid, Codec.Error(reason)); return; }
                AbilityType a = m.AbilityOf(robot);
                lock (_lock)
                    _orderLog.Add(new OrderLogEntry { Time = m.Time, Tick = m.Tick, Robot = robot, Player = NameOf(uid), Words = OrderButtons.AbilityLabel(a), Kind = OrderLogKind.Ability, Code = (int)a });
            });
            return null;
        }

        // ------------------------------------------------------------------ code coaching (series breaks)

        private CoachStatusInfo CoachStatusOf(Seat s, string uid) => new CoachStatusInfo
        {
            Phase = s.Coach, Note = s.CoachNote, Progress = s.CoachProgress, Error = s.CoachError, NewBot = s.CoachNewBot,
            RewritesLeft = _lobby.Rewrites.Left(uid), RewritesPerHour = _lobby.Rewrites.PerHour,
            Seconds = s.Coach == CoachPhase.Rewriting ? (float)(DateTime.UtcNow - s.CoachStarted).TotalSeconds : s.CoachSeconds,
        };

        /// <summary>Display name of a bot as it travels in seats and settings.</summary>
        private string BotDisplayName(string bot) =>
            OnlineCoaching.IsLibrary(bot) ? _lobby.Library.Find(bot)?.Name ?? bot : SampleName(bot ?? "");

        private string CodeOf(string bot)
        {
            if (OnlineCoaching.IsLibrary(bot)) { LibraryBot b = _lobby.Library.Find(bot); return b == null ? "" : _lobby.Library.Code(b); }
            try { return BotSources.Sample(SampleName(bot)); } catch (Exception) { return ""; }
        }

        /// <summary>For each robot whose bot changed since the previous round: who coached it, what they said, and both codes.</summary>
        private RoundRevealInfo Reveal()
        {
            var v = new RoundRevealInfo { Round = _round };
            if (_prevRoundBots == null || _roundBots == null || _start == null) return v;
            for (int i = 0; i < _roundBots.Length && i < _prevRoundBots.Length; i++)
            {
                string was = _prevRoundBots[i], now = _roundBots[i];
                if (was == now) continue;
                // The versions between the two (several rewrites can land in one break), oldest first.
                var chain = new List<LibraryBot>();
                LibraryBot cur = OnlineCoaching.IsLibrary(now) ? _lobby.Library.Find(now) : null;
                while (cur != null && chain.Count < 20 && OnlineCoaching.LibraryPrefix + cur.Id != was)
                {
                    chain.Insert(0, cur);
                    if (cur.ParentId.Length == 0) break;
                    cur = _lobby.Library.Find(cur.ParentId);
                }
                v.Entries.Add(new RevealEntry
                {
                    Robot = i, Player = _start.Names[i],
                    Note = string.Join("\n", chain.Select(b => b.Note).Where(n => n.Length > 0)),
                    Changes = string.Join("\n", chain.Select(b => b.Changes).Where(n => n.Length > 0)),
                    OldName = BotDisplayName(was), NewName = BotDisplayName(now), OldCode = CodeOf(was), NewCode = CodeOf(now),
                });
            }
            return v;
        }

        /// <summary>
        /// A coaching note for the player's seat's bot, during a series break. One rewrite at a time per seat; each one sent
        /// counts against the player's hourly limit (refusals here don't). Progress and the result go to the player only.
        /// </summary>
        public string CoachNote(Connection c, string note)
        {
            note = (note ?? "").Trim();
            string uid;
            int seat, job;
            CoachRequest req;
            LibraryBot parent;
            string parentSample, baseName, who;
            decimal held;
            CancellationTokenSource cts;
            lock (_lock)
            {
                uid = c.User?.Id;
                if (uid == null) return "sign in to coach";
                seat = SeatOf(uid);
                if (seat < 0) return "only seated players can coach";
                if (_state != 2 || _phase != SeriesPhase.Break) return "coaching happens in the break between rounds";
                if (note.Length == 0) return "write a note first";
                if (note.Length > OnlineCoaching.MaxNoteChars) return $"notes are {OnlineCoaching.MaxNoteChars} characters at most";
                Seat s = _seats[seat];
                if (s.Coach == CoachPhase.Rewriting) return "your last rewrite is still running";
                string bot = s.Bot;
                parent = OnlineCoaching.IsLibrary(bot) ? _lobby.Library.Get(uid, bot) : null;
                if (OnlineCoaching.IsLibrary(bot) && parent == null) return "that bot isn't in your library";
                parentSample = parent == null ? SampleName(bot) : "";
                if (parent == null && MatchSetup.MakeSample(parentSample) == null) return "this seat has no bot to coach";
                string code = parent != null ? _lobby.Library.Code(parent) : BotSources.Sample(parentSample);
                baseName = parent != null ? parent.BaseName : parentSample;
                // The server's daily AI budget comes before the player's own hourly count, so a refusal here doesn't use one up.
                who = WhoIs(uid);
                if (!_lobby.Spend.TryBegin(SpendTracker.Rewrite, who, out held)) return SpendTracker.UsedUp;
                if (!_lobby.Rewrites.TryTake(uid, out _, out int minutes))
                {
                    _lobby.Spend.Cancel(held);
                    return $"out of rewrites this hour, back in {minutes} min";
                }

                req = new CoachRequest
                {
                    BotName = parent != null ? parent.Name : parentSample, Code = code, CoachNote = note,
                    PreviousNotes = parent != null ? parent.Notes.ToList() : new List<string>(),
                    MatchSummary = _lastSummaries != null && seat < _lastSummaries.Length ? _lastSummaries[seat] ?? "" : "",
                    Model = OnlineCoaching.Model, Effort = OnlineCoaching.Effort,
                };
                cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                s.CoachJob++;
                job = s.CoachJob;
                s.Coach = CoachPhase.Rewriting; s.CoachNote = note; s.CoachProgress = "Starting"; s.CoachError = ""; s.CoachNewBot = null;
                s.CoachStarted = DateTime.UtcNow; s.CoachSeconds = 0f; s.CoachCts = cts;
                SendTo(uid, Codec.CoachStatus(CoachStatusOf(s, uid)));
                Changed();
                _log.LogInformation("Room {Id}: {User} coaches {Bot}: \"{Note}\"", Id, who, req.BotName, HostInfo.Clip(note));
            }
            _ = Task.Run(() => RunRewrite(uid, seat, job, req, parent, parentSample, baseName, cts, who, held));
            return null;
        }

        private async Task RunRewrite(string uid, int seat, int job, CoachRequest req, LibraryBot parent, string parentSample, string baseName, CancellationTokenSource cts,
            string who, decimal held)
        {
            var clock = Stopwatch.StartNew();
            CoachResult res;
            try
            {
                res = await _lobby.Coach.Rewrite(req, p =>
                {
                    lock (_lock)
                    {
                        Seat s = _seats[seat];
                        if (s.CoachJob != job || s.UserId != uid || s.Coach != CoachPhase.Rewriting) return;
                        s.CoachProgress = p ?? "";
                        SendTo(uid, Codec.CoachStatus(CoachStatusOf(s, uid)));
                    }
                }, cts.Token);
            }
            catch (Exception e)
            {
                _log.LogWarning(e, "Rewrite failed in room {Id}", Id);
                res = new CoachResult { Error = "the rewrite failed on the server" };
            }
            _lobby.Spend.Finish(SpendTracker.Rewrite, held, req.Model, res.InputTokens, res.OutputTokens, res.CacheReadTokens, res.CacheWriteTokens,
                who, Id, clock.ElapsedMilliseconds, res.Success);

            LibraryBot saved = null;
            string error = null;
            if (res.Success && !cts.IsCancellationRequested)
            {
                try
                {
                    int version = _lobby.Library.MaxVersion(uid, baseName) + 1;
                    var notes = parent != null ? parent.Notes.ToList() : new List<string>();
                    notes.Add(req.CoachNote);
                    saved = _lobby.Library.Add(new LibraryBot
                    {
                        OwnerId = uid, Name = $"{baseName.ToUpperInvariant()} V{version}", BaseName = baseName, Version = version,
                        Changes = res.Changes ?? "", Chassis = BotLibrary.ChassisOf(res.Code), ParentId = parent?.Id ?? "", ParentSample = parentSample ?? "",
                        Note = req.CoachNote, Notes = notes, BotTypeName = res.BotTypeName,
                    }, res.Code, res.Assembly);
                }
                catch (Exception e)
                {
                    _log.LogError(e, "Couldn't save a rewrite in room {Id}", Id);
                    error = "the new version couldn't be saved";
                }
            }
            else
            {
                error = string.IsNullOrEmpty(res.Error) ? "the rewrite failed" : res.Error;
                if (res.CompileErrors != null && res.CompileErrors.Count > 0) error += "\n" + string.Join("\n", res.CompileErrors.Take(10));
            }

            lock (_lock)
            {
                Seat s = _seats[seat];
                if (s.CoachJob == job && s.UserId == uid && s.Coach == CoachPhase.Rewriting)
                {
                    s.CoachCts = null;
                    s.CoachSeconds = (float)clock.Elapsed.TotalSeconds;
                    s.CoachProgress = "";
                    if (saved != null)
                    {
                        s.Coach = CoachPhase.Ready;
                        s.CoachNewBot = saved.Entry();
                        // It fights from the next round to start: now, if none is running; else from the round after this one.
                        if (_state == 1) { s.PendingBot = saved.Entry().PickId; s.PendingBotName = saved.Name; }
                        else { s.Bot = saved.Entry().PickId; s.BotName = saved.Name; s.PendingBot = null; s.PendingBotName = null; }
                    }
                    else { s.Coach = CoachPhase.Failed; s.CoachError = error; }
                    SendTo(uid, Codec.CoachStatus(CoachStatusOf(s, uid)));
                    Changed();
                }
                if (saved != null) SendTo(uid, Codec.BotList(_lobby.Library.List(uid)));
            }
            cts.Dispose();
        }

        /// <summary>Stops the player's running rewrite. It still counts against their hourly limit.</summary>
        public string CancelCoach(Connection c)
        {
            lock (_lock)
            {
                string uid = c.User?.Id;
                int seat = SeatOf(uid);
                if (seat < 0) return "only seated players can coach";
                Seat s = _seats[seat];
                if (s.Coach != CoachPhase.Rewriting) return null;
                try { s.CoachCts?.Cancel(); } catch (ObjectDisposedException) { }
                s.CoachJob++;
                s.CoachCts = null;
                s.CoachSeconds = (float)(DateTime.UtcNow - s.CoachStarted).TotalSeconds;
                s.Coach = CoachPhase.Failed; s.CoachProgress = ""; s.CoachError = "Cancelled.";
                SendTo(uid, Codec.CoachStatus(CoachStatusOf(s, uid)));
                Changed();
                return null;
            }
        }

        public bool Closed { get { lock (_lock) return _closed; } }

        public string SalvoPickItem(Connection c, SalvoItem item) => "this room plays the arena, not SALVO";
        public string SalvoBuy(Connection c, SalvoItem item) => "this room plays the arena, not SALVO";
        public void SalvoHold(Connection c, bool on) { }
        public void SalvoResync(Connection c) { }
        public string SalvoSkip(Connection c) => "this room plays the arena, not SALVO";
    }
}
