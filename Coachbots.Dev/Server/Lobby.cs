using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Coach;
using Coachbots.Net;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>All rooms. A connection is in at most one room at a time.</summary>
    public sealed class Lobby
    {
        private const string IdLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I or O
        private readonly ConcurrentDictionary<string, IGameRoom> _rooms = new ConcurrentDictionary<string, IGameRoom>();
        private readonly Random _rng = new Random();
        private readonly ILogger _log;

        /// <summary>Started for tests: rooms may run faster than real time.</summary>
        public bool TestMode { get; }

        /// <summary>Turns players' words into live orders (Claude, or a fake for tests).</summary>
        public IOrderService Orders { get; }
        /// <summary>Live orders per player per hour, across all rooms.</summary>
        public OrderLimiter Limiter { get; }

        /// <summary>Rewrites bots from coaching notes between series rounds (Claude, or a fake for tests).</summary>
        public ICoachService Coach { get; }
        /// <summary>Players' online bot libraries.</summary>
        public BotLibrary Library { get; }
        /// <summary>Rewrites per player per hour, across all rooms (designer 2026-12-16: about 20).</summary>
        public OrderLimiter Rewrites { get; }
        /// <summary>Uploads per player per hour (my call: 30, to keep the compiler from being flooded).</summary>
        public OrderLimiter Uploads { get; } = new OrderLimiter(30);
        /// <summary>The coaching break between series rounds, and the extra wait for rewrites still running (seconds).</summary>
        public float BreakSeconds { get; }
        public float LateSeconds { get; }

        /// <summary>Today's AI spending and the daily cap for all players together (phase 8).</summary>
        public SpendTracker Spend { get; }
        /// <summary>Rooms open at once, and rooms one player may create per hour (my calls: 50 and 20).</summary>
        public int MaxRooms { get; set; } = 50;
        public OrderLimiter RoomsMade { get; set; } = new OrderLimiter(20);
        /// <summary>SALVO gunners: turns players' words into aim (Claude, or a fake for tests).</summary>
        public Coachbots.Salvo.ISalvoTranslator Gunners { get; set; } = new FakeGunners();
        /// <summary>SALVO gunner orders per player per hour, across all rooms (my call: 300, about one per volley for an hour of play).</summary>
        public OrderLimiter GunnerOrders { get; set; } = new OrderLimiter(300);
        /// <summary>Punch!'s corner calls (local play): a fight is about 4-8 minutes of shouting.</summary>
        public OrderLimiter CornerOrders { get; set; } = new OrderLimiter(300);
        /// <summary>SALVO timings in seconds: the shot clock and grace (15 and 4), the shop before each round and the pause after
        /// a volley lands (my calls: 30 and 1.5). Shorter only on test servers.</summary>
        /// <summary>Punch! rooms' corner: the fighter reading its coach (fake on test servers).</summary>
        public ICornerText Corner { get; set; } = new FakeCornerText();
        /// <summary>Punch! rooms: the talk before the first bell, and the break between rounds (0 = the settings' BreakSeconds).</summary>
        public float PunchPreFightSeconds { get; set; } = 25f;
        /// <summary>Punch! play-money wallets per account (phase 11); in memory unless Program gives it the data folder.</summary>
        public PunchWallets Wallets { get; set; } = new PunchWallets(null, null);
        public float PunchBreakSeconds { get; set; }
        /// <summary>Checks only (--dev-auth): a Punch! fight throws at this tick, to see the room survive it. 0: never.</summary>
        public int PunchFailAt { get; set; }
        public float SalvoClockSeconds { get; set; } = 15f;
        public float SalvoGraceSeconds { get; set; } = 4f;
        public float SalvoShopSeconds { get; set; } = 30f;
        public float SalvoAfterVolleySeconds { get; set; } = 1.5f;
        public const string NoMoreRooms = "the server has no space for another room right now: join one from the list, or try again in a few minutes";

        public Lobby(ILogger log, bool testMode, IOrderService orders, OrderLimiter limiter, ICoachService coach, BotLibrary library,
            OrderLimiter rewrites, float breakSeconds, float lateSeconds, SpendTracker spend)
        {
            _log = log; TestMode = testMode; Orders = orders; Limiter = limiter; Spend = spend;
            Coach = coach; Library = library; Rewrites = rewrites; BreakSeconds = breakSeconds; LateSeconds = lateSeconds;
        }

        // ------------------------------------------------------------------ the online bot library

        /// <summary>
        /// Checks and stores a bot coached in single-player. Identical code already in the player's library comes back as
        /// that entry. The code is compiled again here (sandbox rules apply); failures carry the compiler's messages.
        /// Uploads don't count against the rewrite limit.
        /// </summary>
        public UploadReplyInfo Upload(User user, UploadBotInfo info)
        {
            var reply = new UploadReplyInfo { LocalId = info.LocalId ?? "" };
            if (user == null) { reply.Error = "sign in to upload bots"; return reply; }
            string code = info.Code ?? "";
            if (code.Trim().Length == 0) { reply.Error = "the bot has no code"; return reply; }
            if (code.Length > OnlineCoaching.MaxCodeChars) { reply.Error = $"the code is too long ({code.Length} characters, limit {OnlineCoaching.MaxCodeChars})"; return reply; }
            LibraryBot same = Library.FindByCode(user.Id, code);
            if (same != null) { reply.Ok = true; reply.Bot = same.Entry(); return reply; }
            if (!Uploads.TryTake(user.Id, out _, out int minutes)) { reply.Error = $"too many uploads this hour, try again in {minutes} min"; return reply; }
            CompileResult cr = BotCompiler.Compile(code);
            if (!cr.Success) { reply.Error = string.Join("\n", cr.Errors); return reply; }

            string baseName = Clean(info.BaseName, 40);
            string sample = MatchSetup.SampleNames.FirstOrDefault(n => string.Equals(n, baseName, StringComparison.OrdinalIgnoreCase));
            if (sample != null) baseName = sample;
            if (baseName.Length == 0) baseName = "Custom";
            string name = Clean(info.Name, 40).ToUpperInvariant();
            System.Text.RegularExpressions.Match v = System.Text.RegularExpressions.Regex.Match(name, @"\bV(\d{1,4})$");
            int version = v.Success ? int.Parse(v.Groups[1].Value) : 1;
            if (name.Length == 0) name = baseName.ToUpperInvariant();
            var bot = new LibraryBot
            {
                OwnerId = user.Id, Name = name, BaseName = baseName, Version = version, Changes = Clean(info.Changes, 8000),
                Chassis = BotLibrary.ChassisOf(code), LocalId = Clean(info.LocalId, 128), BotTypeName = cr.BotTypeName,
                Notes = (info.Notes ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Clean(n, OnlineCoaching.MaxNoteChars * 2)).ToList(),
            };
            reply.Bot = Library.Add(bot, code, cr.Assembly).Entry();
            reply.Ok = true;
            return reply;
        }

        private static string Clean(string s, int max)
        {
            s = (s ?? "").Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        /// <summary>A bot's code with its parent's, for a diff: the player's own bots only.</summary>
        public BotCodeInfo BotCode(User user, string id)
        {
            var info = new BotCodeInfo { Id = BotLibrary.BareId(id) };
            if (user == null) { info.Error = "sign in to see your bots"; return info; }
            LibraryBot b = Library.Get(user.Id, id);
            if (b == null) { info.Error = "that bot isn't in your library"; return info; }
            info.Name = b.Name;
            info.Code = Library.Code(b);
            LibraryBot parent = b.ParentId.Length > 0 ? Library.Get(user.Id, b.ParentId) : null;
            if (parent != null) { info.ParentName = parent.Name; info.ParentCode = Library.Code(parent); }
            else if (b.ParentSample.Length > 0) { info.ParentName = b.ParentSample; info.ParentCode = BotSources.Sample(b.ParentSample); }
            return info;
        }

        public int RoomCount => _rooms.Count;

        public IReadOnlyList<RoomInfo> List() =>
            _rooms.Values.Select(r => r.Info()).OrderByDescending(i => i.State).ThenBy(i => i.Name).ThenBy(i => i.Id).ToList();

        /// <summary>Creates a room; its creator becomes host and takes the first seat. Returns an error or null.</summary>
        public string Create(Connection owner, RoomConfig config)
        {
            if (owner.User == null) return "sign in to create a room";
            string bad = MatchSetup.Validate(config, TestMode);
            if (bad != null) return bad;
            IGameRoom room;
            lock (_rng)
            {
                // The room the creator is leaving frees a place only if it would close; plainest is to count it as open.
                if (_rooms.Count >= MaxRooms)
                {
                    _log.LogInformation("Room refused for {User}: {Count} rooms are open (the limit)", owner.User.Name, _rooms.Count);
                    return NoMoreRooms;
                }
                if (!RoomsMade.TryTake(owner.User.Id, out _, out int minutes))
                {
                    _log.LogInformation("Room refused for {User}: {PerHour} rooms created this hour (the limit)", owner.User.Name, RoomsMade.PerHour);
                    return $"you've created a lot of rooms this hour, try again in {minutes} min";
                }
            }
            Leave(owner);
            lock (_rng)
            {
                string id;
                do id = new string(Enumerable.Range(0, 4).Select(_ => IdLetters[_rng.Next(IdLetters.Length)]).ToArray());
                while (_rooms.ContainsKey(id));
                room = config.Mode == GameMode.Salvo ? new SalvoRoom(id, config, this, _log)
                    : config.Mode == GameMode.Punch ? new PunchRoom(id, config, this, _log)
                    : (IGameRoom)new Room(id, config, this, _log);
                _rooms[id] = room;
            }
            _log.LogInformation("Room {Id} created by {User}", room.Id, owner.User.Name);
            room.Add(owner, 0);
            return null;
        }

        /// <summary>Joins a room as a watcher; null when in, otherwise why not (no such room, or a Punch! fight full of spectators).</summary>
        public string Watch(Connection c, string id)
        {
            if (!_rooms.TryGetValue((id ?? "").ToUpperInvariant(), out IGameRoom room) || room.Closed) return $"no room '{id}'";
            if (c.Room == room) return null;
            if (room is PunchRoom punch && !punch.HasRoomFor(c)) return PunchRoomRules.Full;
            Leave(c);
            room.Add(c);
            return null;
        }

        public void Leave(Connection c) => c.Room?.Remove(c);

        internal void Close(IGameRoom room)
        {
            if (_rooms.TryRemove(room.Id, out _)) _log.LogInformation("Room {Id} closed", room.Id);
        }
    }
}
