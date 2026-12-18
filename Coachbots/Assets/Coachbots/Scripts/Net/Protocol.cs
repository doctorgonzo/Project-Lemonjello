using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Coachbots.Api;
using Coachbots.Sim;

namespace Coachbots.Net
{
    /// <summary>
    /// Message kinds. Each WebSocket binary message is one byte of kind, then that message's fields. 1-99 go from a
    /// client to the server, 100 and up from the server to clients.
    /// </summary>
    public enum MsgType : byte
    {
        // client -> server
        Hello = 1,        // string session token (null: not signed in; can still list and watch rooms)
        ListRooms = 2,
        CreateRoom = 3,   // RoomConfig; the creator becomes host and takes seat 0 (signed in)
        Watch = 4,        // string roomId; join a room as a watcher (anyone)
        StartMatch = 5,   // host only, once every seated human is ready
        Leave = 6,        // leave the room
        TakeSeat = 7,     // int seat (signed in, room waiting)
        LeaveSeat = 8,
        PickBot = 9,      // string sample bot name, or "" for random
        SetReady = 10,    // bool
        UpdateConfig = 11,// RoomConfig (host only, room waiting; resets everyone's ready)
        Order = 12,       // string: a live order for your own robot (typed or spoken), mid-match
        SlowMo = 13,      // bool: the order line opened (slows the match for everyone, from your budget) or closed
        ListBots = 14,    // ask for your online bot library (signed in) -> BotList
        UploadBot = 15,   // UploadBotInfo: a bot coached in single-player, checked and compiled by the server -> UploadReply
        CoachNote = 16,   // string: a coaching note for your seat's bot, during a series break -> CoachStatus
        CancelCoach = 17, // stop your running rewrite
        GetBotCode = 18,  // string bot id (yours, or one revealed to the room) -> BotCode
        VoteRematch = 19, // bool: after a match or series, vote to go again with the same seats and settings
        PressButton = 20, // byte OrderButton: an instant button for your own robot, mid-match (free; order fields share the order cooldown; energy, repair, mine and drone buttons have their own limits)
        UseAbility = 21,  // fire your robot's one-shot ability, mid-match
        PickAbility = 22, // byte AbilityType: your seat's ability for the next match (room waiting or series break)
        SalvoPickItem = 23, // byte SalvoItem: SALVO weapon picker for your next shot (hidden from others until the volley fires)
        SalvoBuy = 24,    // byte SalvoItem: buy one in the SALVO shop (between rounds)
        PunchBet = 25,    // protocol 12: byte BetMarket, int option, long stake: a watcher's bet on the room's fight (before the bell or between rounds)
        PunchFlashAnswer = 26, // protocol 12: int round, int option: a watcher's answer to the bookie's question (before its lock)
        PunchListen = 27, // protocol 12: bool: a watcher hears both coaches' live voices (listen in) or stops
        PunchVoice = 28,  // protocol 12: PunchVoiceChunk: a coach's voice while the talk button is held (relayed to listening watchers only, never stored)
        SalvoHold = 30,   // protocol 15: bool: this player is typing or talking, so the volley doesn't fire early under them
        SalvoResync = 31, // protocol 15: the player's copy of the round drifted: send the round and its volleys again
        SalvoSkip = 32,   // protocol 15: every player's cannon is out: play the computers' remaining volleys at once
        PunchVoiceShare = 29, // protocol 12: bool: this player lets watchers hear their voice (the opt-out setting; off until the client says so)

        // server -> client
        Welcome = 101,    // int clientId, int protocol, bool signedIn, string userId, string name
        RoomList = 102,   // RoomInfo[]
        RoomState = 103,  // RoomStateInfo: sent on joining and after every change
        MatchStart = 104, // MatchStartInfo
        Frame = 105,      // Frame
        MatchEnd = 106,   // MatchEndInfo
        Error = 107,      // string
        OrderReply = 108, // OrderReplyInfo, to the player who gave the order only
        PlayerStatus = 109,// PlayerStatusInfo, to one player: slow-mo budget and orders left
        SlowMoState = 110,// SlowMoInfo, to everyone in the room when slow-mo starts or stops
        MatchOrders = 111,// OrderLogEntry[], to everyone after the match: every order, revealed
        BotList = 112,    // BotEntry[]: your online library, newest first (after ListBots, uploads and rewrites)
        UploadReply = 113,// UploadReplyInfo
        CoachStatus = 114,// CoachStatusInfo, to the coaching player only, on every change of their rewrite
        RoundReveal = 115,// RoundRevealInfo, to everyone after each series round: the code changes that fought in it
        BotCode = 116,    // BotCodeInfo
        OrdersState = 117,// OrdersStateInfo, to one player: their robot's orders in force, energy routing, cooldowns, mines and drone (after a press or typed order, and on rejoining)
        SalvoRound = 118, // SalvoRoundStartInfo, to everyone: a SALVO round began (seed and setups rebuild its match)
        SalvoVolley = 119,// SalvoVolleyInfo, to everyone: the orders of a volley that just fired (words and replies revealed), and the state hash after it
        SalvoState = 120, // SalvoStateInfo, to everyone: SALVO phase, clock, money, items and wins (on every change)
        SalvoRadio = 121, // SalvoRadioInfo, to one player: their gunner's answer, aim and weapon
        PunchStart = 122, // PunchStartInfo, to everyone: a Punch! fight began (seed and fighters rebuild its match)
        PunchClock = 123, // PunchClockInfo, to everyone: play the fight up to this tick (and the state hash there)
        PunchOrders = 124,// PunchOrdersInfo, to everyone: a fighter's plan going in, with its tick
        PunchCorner = 125,// PunchCornerInfo, to everyone: words, answers and barks from either corner
        PunchBoard = 126, // protocol 12: PunchBoard, to watchers: the prices (before the first bell, and each break)
        PunchFlash = 127, // protocol 12: FlashQuestion, to each watcher: the bookie's question (with your answer), and again settled at the bell
        PunchBook = 128,  // protocol 12: PunchBookInfo, to one watcher: their chips, record, bets, and what just happened
        PunchVoiceOut = 129, // protocol 12: PunchVoiceChunk with its corner, to watchers listening in
        PunchListeners = 130, // protocol 12: int: how many watchers are listening in (coaches see "N LISTENING")
    }

    /// <summary>
    /// Online code coaching (multiplayer phase 5; designer 2026-12-16): rewrites use Claude Sonnet 5.5 for speed; a
    /// 150 s break between series rounds (everyone READY ends it early), then up to 60 s more for rewrites still running;
    /// each round's code changes are revealed to the room after that round; about 20 rewrites per player per hour, the
    /// count always shown.
    /// </summary>
    public static class OnlineCoaching
    {
        public const string Model = "claude-sonnet-5-5";
        public const string Effort = "medium";
        public static float BreakSeconds => 150f;
        public static float LateWaitSeconds => 60f;
        public const int RewritesPerHour = 20;
        public const int MaxNoteChars = 600;
        public const int MaxCodeChars = 120_000;
        /// <summary>Library bots travel in seat and match settings as this prefix plus their id; samples by bare name.</summary>
        public const string LibraryPrefix = "lib:";
        public static bool IsLibrary(string bot) => bot != null && bot.StartsWith(LibraryPrefix, StringComparison.Ordinal);
        public static readonly int[] BestOfChoices = { 1, 3, 5, 7 };
    }

    /// <summary>Where a seated player's rewrite stands, as everyone in the room sees it.</summary>
    public enum CoachPhase : byte { None = 0, Rewriting = 1, Ready = 2, Failed = 3 }

    /// <summary>Where a room's series stands.</summary>
    public enum SeriesPhase : byte
    {
        /// <summary>No series running (the room is waiting for its host to start).</summary>
        None = 0,
        Playing = 1,
        /// <summary>The coaching break between rounds.</summary>
        Break = 2,
        /// <summary>The break is over; waiting (up to 60 s) for rewrites still running.</summary>
        Late = 3,
        /// <summary>The series just ended; the room shows the final result until something changes.</summary>
        Over = 4,
    }

    /// <summary>A room's series: rounds, wins and the break clock.</summary>
    public sealed class SeriesInfo
    {
        public int BestOf = 1;
        /// <summary>The round playing, or the one about to play during a break (1-based); 0 before the first.</summary>
        public int Round;
        public SeriesPhase Phase;
        /// <summary>Seconds left in the break or the late wait, when the message was sent.</summary>
        public float SecondsLeft;
        /// <summary>Round wins by side: team index with teams, robot index otherwise.</summary>
        public int[] Wins = Array.Empty<int>();
        /// <summary>Each finished round's winning side, or -1 for a draw.</summary>
        public int[] RoundWinners = Array.Empty<int>();
        /// <summary>The series winner (a side) once Over, -1 for a draw.</summary>
        public int Winner = -1;
    }

    /// <summary>A bot in a player's online library.</summary>
    public sealed class BotEntry
    {
        public string Id = "";
        public string Name = "";
        /// <summary>The sample it descends from.</summary>
        public string BaseName = "";
        public int Version;
        /// <summary>What the last rewrite changed, one line per change.</summary>
        public string Changes = "";
        public ChassisType Chassis;
        /// <summary>The library bot it was rewritten from, or "" (a sample, or an upload).</summary>
        public string ParentId = "";
        /// <summary>The single-player library id it was uploaded from, or "".</summary>
        public string LocalId = "";
        /// <summary>The value to pick it with: <see cref="OnlineCoaching.LibraryPrefix"/> + Id.</summary>
        public string PickId => OnlineCoaching.LibraryPrefix + Id;
    }

    /// <summary>A bot coached in single-player, sent for the online library.</summary>
    public sealed class UploadBotInfo
    {
        public string LocalId = "";
        public string Name = "";
        public string BaseName = "";
        public string Changes = "";
        public string Code = "";
        /// <summary>Its coaching notes so far (rewrites online continue from them).</summary>
        public string[] Notes = Array.Empty<string>();
    }

    public sealed class UploadReplyInfo
    {
        public string LocalId = "";
        public bool Ok;
        public string Error = "";
        /// <summary>The library entry (also when the same code was uploaded before).</summary>
        public BotEntry Bot;
    }

    /// <summary>The coaching player's own view of their rewrite.</summary>
    public sealed class CoachStatusInfo
    {
        public CoachPhase Phase;
        public string Note = "";
        /// <summary>The latest progress line while rewriting.</summary>
        public string Progress = "";
        public string Error = "";
        /// <summary>The new version, once Ready (it fights from the next round).</summary>
        public BotEntry NewBot;
        public int RewritesLeft;
        public int RewritesPerHour;
        /// <summary>Seconds the rewrite has taken (so far).</summary>
        public float Seconds;
    }

    /// <summary>One robot's code change that fought in a round, revealed after it.</summary>
    public sealed class RevealEntry
    {
        public int Robot;
        public string Player = "";
        public string Note = "";
        public string Changes = "";
        public string OldName = "";
        public string NewName = "";
        public string OldCode = "";
        public string NewCode = "";
    }

    public sealed class RoundRevealInfo
    {
        /// <summary>The round these changes fought in (1-based).</summary>
        public int Round;
        public List<RevealEntry> Entries = new List<RevealEntry>();
    }

    /// <summary>A bot's source, with its parent's for a diff.</summary>
    public sealed class BotCodeInfo
    {
        public string Id = "";
        public string Name = "";
        public string Code = "";
        public string ParentName = "";
        public string ParentCode = "";
        /// <summary>Why there's no code (not yours, unknown id).</summary>
        public string Error = "";
    }

    /// <summary>The answer to one live order, sent only to the player who gave it.</summary>
    public sealed class OrderReplyInfo
    {
        public bool Ok;
        public int Robot = -1;
        /// <summary>The robot's radioed acknowledgement.</summary>
        public string Reply = "";
        /// <summary>Why it failed (when not Ok).</summary>
        public string Error = "";
        /// <summary>The orders now in force, as CoachOrders.ToString() shows them.</summary>
        public string Summary = "";
        /// <summary>The words that were sent.</summary>
        public string Words = "";
        /// <summary>Match seconds until the next order is allowed.</summary>
        public float Cooldown;
        public int OrdersLeft;
        public int Milliseconds;
    }

    /// <summary>One player's own limits during a match.</summary>
    public sealed class PlayerStatusInfo
    {
        /// <summary>The robot this player controls, or -1.</summary>
        public int Robot = -1;
        public float SlowMoLeft;
        public float SlowMoBudget;
        public int OrdersLeft;
        public int OrdersPerHour;
    }

    /// <summary>Whether the match is slowed down for an order, and by whom.</summary>
    public sealed class SlowMoInfo
    {
        public bool On;
        public float Factor = 1f;
        /// <summary>Names of the players holding it, joined for display.</summary>
        public string Who = "";
    }

    /// <summary>What an <see cref="OrderLogEntry"/> records.</summary>
    public enum OrderLogKind : byte
    {
        /// <summary>A typed (or spoken) order, translated by the AI.</summary>
        Typed = 0,
        /// <summary>An order button press. Code = (int)OrderButton; Words = its label.</summary>
        Button = 1,
        /// <summary>The robot's ability fired. Code = (int)AbilityType; Words = its name.</summary>
        Ability = 2,
        /// <summary>The ability picked for the match (at time 0, used or not). Code = (int)AbilityType; Words = its name.</summary>
        AbilityPick = 3,
    }

    /// <summary>One order, button press or ability given during a match, revealed to everyone after it ends.</summary>
    public sealed class OrderLogEntry
    {
        public float Time;
        /// <summary>The match tick it was given before (it took effect at the start of this tick).</summary>
        public int Tick;
        public int Robot;
        public string Player = "";
        public string Words = "";
        public string Summary = "";
        public string Reply = "";
        public OrderLogKind Kind;
        public int Code;
    }

    /// <summary>A player's own robot's orders in force, from the server. MatchMirror.ApplyOrders copies them into the mirror.</summary>
    public sealed class OrdersStateInfo
    {
        public int Robot = -1;
        public CoachOrders Orders = CoachOrders.None;
        /// <summary>Match seconds when orders were last given (the cooldown runs from here), or -infinity.</summary>
        public float LastOrderTime = float.NegativeInfinity;
        /// <summary>The robot's energy routing (pending switch included).</summary>
        public EnergyMode Energy;
        /// <summary>Match seconds of the last energy switch (its 8 s cooldown runs from here), or -infinity.</summary>
        public float LastEnergyTime = float.NegativeInfinity;
        /// <summary>Match seconds of the last repair-priority press (its cooldown runs from here), or -infinity.</summary>
        public float LastRepairTime = float.NegativeInfinity;
        /// <summary>Mines left to drop (one about to drop counts as dropped).</summary>
        public int MinesLeft = -1;
        /// <summary>True once the drone has been called this round.</summary>
        public bool DroneCalled;

        /// <summary>The robot's state as its owner's bar needs it, read from the (server's) match.</summary>
        public static OrdersStateInfo Of(Match m, int robot)
        {
            Robot r = m.Robots[robot];
            return new OrdersStateInfo
            {
                Robot = robot, Orders = r.PendingOrders ?? r.Orders, LastOrderTime = r.LastOrderTime, Energy = r.PendingEnergy ?? r.EnergyMode,
                LastEnergyTime = r.LastEnergyTime, LastRepairTime = r.LastRepairOrderTime, MinesLeft = m.MinesLeft(robot), DroneCalled = m.DroneCalled(robot),
            };
        }
    }

    /// <summary>One line of the lobby list.</summary>
    public sealed class RoomInfo
    {
        public string Id = "";
        public string Name = "";
        /// <summary>0 waiting, 1 playing.</summary>
        public byte State;
        public int Robots;
        /// <summary>Seats taken by people (the rest are filled by AI bots).</summary>
        public int Humans;
        public int Watchers;
        public bool Teams;
        public int Drones;
        public string HostName = "";
        public GameMode Mode = GameMode.Arena;
    }

    /// <summary>Which game a room plays.</summary>
    public enum GameMode : byte { Arena = 0, Salvo = 1, Punch = 2 }

    /// <summary>A room's rules, set by its host. Turned into <see cref="MatchSettings"/> when a match starts.</summary>
    public sealed class RoomConfig
    {
        public string Name = "";
        public int Robots = 2;
        public bool Teams;
        /// <summary>Index into ArenaLayouts.All, or -1 for a random arena each match.</summary>
        public int Arena = -1;
        public int Drones;
        public bool RadarThroughCover = false;
        public float RadarMoving = 0.9375f;
        public float RadarStill = 1f;
        /// <summary>Playback speed; above 1 only on a server started for tests.</summary>
        public float Speed = 1f;
        /// <summary>Rounds in the series: 1 (a single match), 3, 5 or 7. Coaching breaks come between rounds.</summary>
        public int BestOf = 1;
        /// <summary>The game the room plays, fixed when the room is made. SALVO rooms seat 2 to 6 cannons.</summary>
        public GameMode Mode = GameMode.Arena;
        /// <summary>Punch! rooms: a title fight (PunchConfig.TitleRounds instead of Rounds).</summary>
        public bool Title;
        /// <summary>SALVO rooms: how good the computer gunners are (SalvoSkill: 0 easy, 1 normal, 2 hard).</summary>
        public byte Skill = 1;

        public RoomConfig Clone() => (RoomConfig)MemberwiseClone();
    }

    public sealed class SeatInfo
    {
        /// <summary>The person in this seat, or null when an AI bot will fill it.</summary>
        public string UserId;
        public string Name = "";
        /// <summary>Their bot: a sample name, "lib:" + a library id, or "" for random.</summary>
        public string Bot = "";
        /// <summary>The bot's display name ("SKIRMISHER V3"), "" for random.</summary>
        public string BotName = "";
        /// <summary>Their rewrite during a series break.</summary>
        public CoachPhase Coach;
        /// <summary>
        /// They voted REMATCH after the last match or series (designer 2026-12-16: it starts once most players have voted;
        /// players who didn't are moved to watching and their seats go to AI bots).
        /// </summary>
        public bool Rematch;
        public bool Ready;
        /// <summary>The seat's person is connected (a seat stays theirs through a match if they drop).</summary>
        public bool Connected;
        /// <summary>
        /// The one-shot ability picked for this seat. Only its own player sees it: everyone else gets None (designer
        /// 2026-12-16: picks stay hidden until the ability is fired or the match's reveal).
        /// </summary>
        public AbilityType Ability;
        public bool Taken => UserId != null;
    }

    /// <summary>Everything a client needs to draw a room screen.</summary>
    public sealed class RoomStateInfo
    {
        public string Id = "";
        public RoomConfig Config = new RoomConfig();
        /// <summary>0 waiting, 1 playing, 2 in a series break (coaching).</summary>
        public byte State;
        public string HostUserId;
        public SeatInfo[] Seats = Array.Empty<SeatInfo>();
        public int Watchers;
        /// <summary>The last match's winner (team), -1 for a draw, -2 when no match has been played yet.</summary>
        public int LastWinner = -2;
        public string LastReason = "";
        public string LastWinnerName = "";
        public SeriesInfo Series = new SeriesInfo();
    }

    public sealed class MatchStartInfo
    {
        public string RoomId = "";
        public MatchSettings Settings = new MatchSettings();
        public string[] Names = Array.Empty<string>();
        public ChassisType[] Chassis = Array.Empty<ChassisType>();
        public int[] Teams = Array.Empty<int>();
        /// <summary>For each robot, the user id of the person coaching it, or null for an AI seat.</summary>
        public string[] Owners = Array.Empty<string>();
    }

    public struct RobotState
    {
        public Vec2 Position;
        public float Heading, Speed, Turret, Radar, RadarRange, Energy, Integrity;
        /// <summary>Seconds spent still and up close (the sitting-duck warning ring).</summary>
        public float StillUpClose;
        public bool Alive, CanMove, SittingDuck;
        /// <summary>The part being repaired, or -1.</summary>
        public sbyte Repairing;
        public float[] PartHealth, PartArmor;
        /// <summary>The robot's ability once it has been fired; None before (picks stay hidden until used).</summary>
        public AbilityType Ability;
        public bool AbilityUsed;
        /// <summary>Ticks left of its running ability effect.</summary>
        public ushort AbilityTicks;
    }

    public struct ProjectileState
    {
        public sbyte Owner;
        public WeaponType Weapon;
        public Vec2 Position, Velocity;
    }

    public struct PickupState
    {
        public Vec2 Position;
        public float Energy;
    }

    public struct DroneState
    {
        public int Id;
        public Vec2 Position, Velocity;
        public float GunHeading, Health, MaxHealth;
        public sbyte Target;
        /// <summary>The robot whose coach called it, or -1 for a hostile drone.</summary>
        public sbyte Owner;
        /// <summary>Tick a called drone leaves (0 for hostile drones).</summary>
        public int ExpireTick;
    }

    /// <summary>A robot's player-decision state. Energy routing and mines left are hidden from other teams (Even and -1 in their frames).</summary>
    public struct TacticsState
    {
        public EnergyMode Energy;
        /// <summary>Mines left, or -1 when this viewer isn't told.</summary>
        public sbyte MinesLeft;
        public bool DroneCalled;
        /// <summary>Ticks left of a mine's slow.</summary>
        public ushort SlowTicks;
    }

    public struct MineState
    {
        public int Id;
        public sbyte Owner;
        public Vec2 Position;
        public bool Armed;
        /// <summary>Bit t: team t knows this mine.</summary>
        public byte RevealedTo;
    }

    /// <summary>The zone and the hold times (the same for every viewer).</summary>
    public sealed class ZoneState
    {
        public bool Active;
        public Vec2 Center;
        public float Radius;
        public int NextMoveTick, Spots;
        public sbyte Holder = -1;
        public bool Contested;
        /// <summary>Hold ticks by team.</summary>
        public int[] HoldTicks = Array.Empty<int>();
    }

    /// <summary>One snapshot of the whole match, plus the events since the previous frame.</summary>
    public sealed class Frame
    {
        public int Tick;
        public RobotState[] Robots = Array.Empty<RobotState>();
        public ProjectileState[] Projectiles = Array.Empty<ProjectileState>();
        public PickupState[] Pickups = Array.Empty<PickupState>();
        public DroneState[] Drones = Array.Empty<DroneState>();
        /// <summary>Health of every cover chunk, in Match.CoverChunks order (0 = destroyed). Sent whole in every frame, so a late joiner is exact.</summary>
        public float[] Cover = Array.Empty<float>();
        /// <summary>Health of an undamaged chunk. Lets the encoding spend 2 bits on each chunk that is whole or gone.</summary>
        public float CoverFull;
        /// <summary>Each robot's energy routing, mines left, drone and slow (redacted per viewer, see <see cref="For"/>).</summary>
        public TacticsState[] Tactics = Array.Empty<TacticsState>();
        /// <summary>The mines this viewer may know (see <see cref="For"/>); a captured frame holds them all.</summary>
        public MineState[] Mines = Array.Empty<MineState>();
        public ZoneState Zone = new ZoneState();
        public SimEvent[] Events = Array.Empty<SimEvent>();

        /// <summary>
        /// Hidden information this viewer may not have: events only a robot's own team gets (a mine drop, an energy switch).
        /// </summary>
        public static bool TeamPrivate(SimEvent e) => e.Type == SimEventType.MineDropped || e.Type == SimEventType.EnergyModeChanged;

        /// <summary>
        /// This frame as one viewer may see it (designer 2026-12-16: choices stay hidden from opponents). viewerTeam is the
        /// team of the robot the viewer coaches, or -1 for a watcher. Other teams' energy routing reads Even and their mines
        /// left -1; mines are listed only if they're the viewer team's own or revealed to that team (a watcher sees mines
        /// revealed to anyone); team-private events (TeamPrivate) of other teams are left out. Everything else is shared.
        /// The arrays that change are copies; the rest is shared with this frame.
        /// </summary>
        public Frame For(int viewerTeam, IReadOnlyList<int> robotTeams)
        {
            int TeamOf(int robot) => robotTeams != null && robot >= 0 && robot < robotTeams.Count ? robotTeams[robot] : robot;
            var f = (Frame)MemberwiseClone();
            f.Tactics = new TacticsState[Tactics.Length];
            for (int i = 0; i < Tactics.Length; i++)
            {
                TacticsState t = Tactics[i];
                if (TeamOf(i) != viewerTeam) { t.Energy = EnergyMode.Even; t.MinesLeft = -1; }
                f.Tactics[i] = t;
            }
            var mines = new List<MineState>(Mines.Length);
            foreach (MineState k in Mines)
            {
                int team = TeamOf(k.Owner);
                bool known = viewerTeam < 0 ? k.RevealedTo != 0 : team == viewerTeam || (viewerTeam < 8 && (k.RevealedTo & (1 << viewerTeam)) != 0);
                if (known) mines.Add(k);
            }
            f.Mines = mines.ToArray();
            var events = new List<SimEvent>(Events.Length);
            foreach (SimEvent e in Events)
                if (!TeamPrivate(e) || TeamOf(e.Robot) == viewerTeam) events.Add(e);
            f.Events = events.ToArray();
            return f;
        }

        /// <summary>Takes a snapshot of a match, with its events from index <paramref name="firstEvent"/> on.</summary>
        public static Frame Capture(Match m, int firstEvent)
        {
            var f = new Frame { Tick = m.Tick, Robots = new RobotState[m.Robots.Count] };
            for (int i = 0; i < f.Robots.Length; i++)
            {
                Robot r = m.Robots[i];
                var s = new RobotState
                {
                    Position = r.Position, Heading = r.Heading, Speed = r.Speed, Turret = r.TurretHeading, Radar = r.RadarHeading,
                    RadarRange = r.CurrentRadarRange(m.Config), Energy = r.Energy, Integrity = r.Integrity, StillUpClose = r.StillUpCloseSeconds,
                    Alive = r.Alive, CanMove = r.CanMove, SittingDuck = r.SittingDuck,
                    Repairing = r.Repairing.HasValue ? (sbyte)r.Repairing.Value : (sbyte)-1,
                    PartHealth = new float[Robot.PartCount], PartArmor = new float[Robot.PartCount],
                };
                for (int p = 0; p < Robot.PartCount; p++) { s.PartHealth[p] = r.Parts[p].Health; s.PartArmor[p] = r.Parts[p].Armor; }
                s.AbilityUsed = r.AbilityUsed;
                s.Ability = r.AbilityUsed ? r.Ability : AbilityType.None;
                s.AbilityTicks = (ushort)Math.Min(ushort.MaxValue, Math.Max(0, r.AbilityTicksLeft));
                f.Robots[i] = s;
            }
            f.Projectiles = new ProjectileState[m.Projectiles.Count];
            for (int i = 0; i < f.Projectiles.Length; i++)
            {
                Projectile p = m.Projectiles[i];
                f.Projectiles[i] = new ProjectileState { Owner = (sbyte)p.Owner, Weapon = p.Weapon, Position = p.Position, Velocity = p.Velocity };
            }
            f.Pickups = new PickupState[m.Pickups.Count];
            for (int i = 0; i < f.Pickups.Length; i++) f.Pickups[i] = new PickupState { Position = m.Pickups[i].Position, Energy = m.Pickups[i].Energy };
            f.Drones = new DroneState[m.Drones.Count];
            for (int i = 0; i < f.Drones.Length; i++)
            {
                Drone d = m.Drones[i];
                f.Drones[i] = new DroneState
                {
                    Id = d.Id, Position = d.Position, Velocity = d.Velocity, GunHeading = d.GunHeading,
                    Health = d.Health, MaxHealth = d.MaxHealth, Target = (sbyte)d.Target, Owner = (sbyte)d.Owner, ExpireTick = d.ExpireTick,
                };
            }
            f.Tactics = new TacticsState[m.Robots.Count];
            for (int i = 0; i < f.Tactics.Length; i++)
            {
                Robot r = m.Robots[i];
                f.Tactics[i] = new TacticsState
                {
                    Energy = r.EnergyMode, MinesLeft = (sbyte)Math.Max(-1, Math.Min(100, r.MinesLeft)), DroneCalled = r.DroneCalled,
                    SlowTicks = (ushort)Math.Min(ushort.MaxValue, Math.Max(0, r.SlowTicksLeft)),
                };
            }
            f.Mines = new MineState[m.Mines.Count];
            for (int i = 0; i < f.Mines.Length; i++)
            {
                Mine k = m.Mines[i];
                f.Mines[i] = new MineState { Id = k.Id, Owner = (sbyte)k.Owner, Position = k.Position, Armed = k.Armed, RevealedTo = (byte)k.RevealedTo };
            }
            Zone z = m.Zone;
            f.Zone = new ZoneState
            {
                Active = z != null, Center = z?.Center ?? Vec2.Zero, Radius = z?.Radius ?? 0f, NextMoveTick = z?.NextMoveTick ?? 0, Spots = z?.Spots ?? 0,
                Holder = (sbyte)m.ZoneHolder, Contested = m.ZoneContested, HoldTicks = (int[])m.ZoneHoldTicks.Clone(),
            };
            f.Cover = new float[m.CoverChunks.Count];
            for (int i = 0; i < f.Cover.Length; i++) f.Cover[i] = m.CoverChunks[i].Health;
            f.CoverFull = f.Cover.Length > 0 ? m.CoverChunks[0].MaxHealth : 0f;
            int n = Math.Max(0, m.Events.Count - firstEvent);
            f.Events = new SimEvent[n];
            for (int i = 0; i < n; i++) f.Events[i] = m.Events[firstEvent + i];
            return f;
        }
    }

    public sealed class MatchEndInfo
    {
        public int Winner;
        public string Reason = "";
        public int Ticks;
        public ulong StateHash;
    }

    /// <summary>
    /// Encodes and decodes messages. Little-endian binary; floats travel as exact 32-bit values, so a decoded frame
    /// re-encodes to the same bytes (the stream checks compare frames that way).
    /// </summary>
    public static class Codec
    {
        public const int ProtocolVersion = 16; // 16: Punch! circling counts and the computer's corner goes back to its plan after a stun (the fight's numbers again: an older build's copy would drift); 15: SALVO fires once everyone's order is in (hold, resync and skip messages), round pay and series totals in the state, the computer gunners' skill in the room settings; 14: Punch! combinations and single shots in the orders and the state; 13: Punch! heavy hands (new fight numbers, so an older build's copy of a fight would drift) and three more fight totals in the state; 12: Punch! betting and listen-in (phase 11), the crowd and showboating in the state and orders (phase 12); 8: Welcome carries the server's game settings; 9: Punch! rooms; 10: Punch! phase 9 (head orders, stuns, haymakers in the state)
        /// <summary>Largest message a client may send; anything bigger is refused (bot uploads are the big ones).</summary>
        public const int MaxClientMessage = 320 * 1024;

        // ------------------------------------------------------------------ building messages

        public static byte[] Build(MsgType type, Action<BinaryWriter> body = null)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                w.Write((byte)type);
                body?.Invoke(w);
            }
            return ms.ToArray();
        }

        public static byte[] Hello(string token) => Build(MsgType.Hello, w => WriteString(w, token));
        public static byte[] ListRooms() => Build(MsgType.ListRooms);
        public static byte[] CreateRoom(RoomConfig c) => Build(MsgType.CreateRoom, w => Write(w, c));
        public static byte[] Watch(string roomId) => Build(MsgType.Watch, w => WriteString(w, roomId));
        public static byte[] StartMatch() => Build(MsgType.StartMatch);
        public static byte[] Leave() => Build(MsgType.Leave);
        public static byte[] TakeSeat(int seat) => Build(MsgType.TakeSeat, w => w.Write(seat));
        public static byte[] LeaveSeat() => Build(MsgType.LeaveSeat);
        public static byte[] PickBot(string bot) => Build(MsgType.PickBot, w => WriteString(w, bot ?? ""));
        public static byte[] SetReady(bool ready) => Build(MsgType.SetReady, w => w.Write(ready));
        public static byte[] UpdateConfig(RoomConfig c) => Build(MsgType.UpdateConfig, w => Write(w, c));
        public static byte[] Order(string words) => Build(MsgType.Order, w => WriteString(w, words));
        public static byte[] SlowMo(bool on) => Build(MsgType.SlowMo, w => w.Write(on));
        public static byte[] ListBots() => Build(MsgType.ListBots);
        public static byte[] UploadBot(UploadBotInfo b) => Build(MsgType.UploadBot, w =>
        {
            WriteString(w, b.LocalId); WriteString(w, b.Name); WriteString(w, b.BaseName); WriteString(w, b.Changes); WriteString(w, b.Code);
            w.Write(b.Notes.Length); foreach (string n in b.Notes) WriteString(w, n);
        });
        public static UploadBotInfo ReadUploadBot(BinaryReader r)
        {
            var b = new UploadBotInfo
            {
                LocalId = ReadString(r, 128) ?? "", Name = ReadString(r, 64) ?? "", BaseName = ReadString(r, 64) ?? "",
                Changes = ReadString(r, 8192) ?? "", Code = ReadString(r, OnlineCoaching.MaxCodeChars) ?? "",
            };
            b.Notes = new string[ReadCount(r, 200)];
            for (int i = 0; i < b.Notes.Length; i++) b.Notes[i] = ReadString(r, OnlineCoaching.MaxNoteChars * 2) ?? "";
            return b;
        }
        public static byte[] CoachNote(string note) => Build(MsgType.CoachNote, w => WriteString(w, note));
        public static byte[] CancelCoach() => Build(MsgType.CancelCoach);
        public static byte[] GetBotCode(string id) => Build(MsgType.GetBotCode, w => WriteString(w, id));
        public static byte[] VoteRematch(bool yes) => Build(MsgType.VoteRematch, w => w.Write(yes));
        public static byte[] PressButton(OrderButton b) => Build(MsgType.PressButton, w => w.Write((byte)b));
        public static byte[] UseAbility() => Build(MsgType.UseAbility);
        public static byte[] PickAbility(AbilityType a) => Build(MsgType.PickAbility, w => w.Write((byte)a));

        public static byte[] OrdersState(OrdersStateInfo o) => Build(MsgType.OrdersState, w =>
        {
            CoachOrders c = o.Orders ?? CoachOrders.None;
            w.Write(o.Robot); w.Write(o.LastOrderTime);
            w.Write((byte)c.Stance); w.Write(c.PreferredRange); w.Write((byte)c.Flank); w.Write((byte)c.Cover); w.Write(c.RetreatBelow);
            w.Write(c.TargetPart.HasValue ? (sbyte)c.TargetPart.Value : (sbyte)-1); w.Write((byte)c.Pickups);
            WriteString(w, c.Note); w.Write(c.Version); w.Write(c.IssuedAt);
            w.Write((byte)c.RepairFirst); w.Write((byte)c.Zone);
            w.Write((byte)o.Energy); w.Write(o.LastEnergyTime); w.Write(o.LastRepairTime); w.Write(o.MinesLeft); w.Write(o.DroneCalled);
        });
        public static OrdersStateInfo ReadOrdersState(BinaryReader r)
        {
            var o = new OrdersStateInfo { Robot = r.ReadInt32(), LastOrderTime = r.ReadSingle() };
            var stance = (Stance)r.ReadByte(); float range = r.ReadSingle(); var flank = (FlankSide)r.ReadByte(); var cover = (CoverUse)r.ReadByte();
            float retreat = r.ReadSingle(); sbyte part = r.ReadSByte(); var pickups = (PickupPolicy)r.ReadByte();
            string note = ReadString(r, 4096) ?? ""; int version = r.ReadInt32(); float issued = r.ReadSingle();
            var repair = (RepairPriority)r.ReadByte(); var zone = (ZonePolicy)r.ReadByte();
            o.Orders = new CoachOrders(stance, range, flank, cover, retreat, part >= 0 ? (PartId?)part : null, pickups, note, version, issued, repair, zone);
            o.Energy = (EnergyMode)r.ReadByte(); o.LastEnergyTime = r.ReadSingle(); o.LastRepairTime = r.ReadSingle(); o.MinesLeft = r.ReadInt32(); o.DroneCalled = r.ReadBoolean();
            return o;
        }

        public static void Write(BinaryWriter w, BotEntry b)
        {
            w.Write(b != null);
            if (b == null) return;
            WriteString(w, b.Id); WriteString(w, b.Name); WriteString(w, b.BaseName); w.Write(b.Version); WriteString(w, b.Changes);
            w.Write((byte)b.Chassis); WriteString(w, b.ParentId); WriteString(w, b.LocalId);
        }
        public static BotEntry ReadBotEntry(BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;
            return new BotEntry
            {
                Id = ReadString(r, 128) ?? "", Name = ReadString(r, 64) ?? "", BaseName = ReadString(r, 64) ?? "", Version = r.ReadInt32(),
                Changes = ReadString(r, 8192) ?? "", Chassis = (ChassisType)r.ReadByte(), ParentId = ReadString(r, 128) ?? "", LocalId = ReadString(r, 128) ?? "",
            };
        }

        public static byte[] BotList(IReadOnlyList<BotEntry> bots) => Build(MsgType.BotList, w => { w.Write(bots.Count); foreach (BotEntry b in bots) Write(w, b); });
        public static List<BotEntry> ReadBotList(BinaryReader r)
        {
            int n = ReadCount(r, 10000);
            var list = new List<BotEntry>(n);
            for (int i = 0; i < n; i++) list.Add(ReadBotEntry(r));
            return list;
        }

        public static byte[] UploadReply(UploadReplyInfo u) => Build(MsgType.UploadReply, w => { WriteString(w, u.LocalId); w.Write(u.Ok); WriteString(w, u.Error); Write(w, u.Bot); });
        public static UploadReplyInfo ReadUploadReply(BinaryReader r) => new UploadReplyInfo
        {
            LocalId = ReadString(r, 128) ?? "", Ok = r.ReadBoolean(), Error = ReadString(r, 8192) ?? "", Bot = ReadBotEntry(r),
        };

        public static byte[] CoachStatus(CoachStatusInfo s) => Build(MsgType.CoachStatus, w =>
        {
            w.Write((byte)s.Phase); WriteString(w, s.Note); WriteString(w, s.Progress); WriteString(w, s.Error); Write(w, s.NewBot);
            w.Write(s.RewritesLeft); w.Write(s.RewritesPerHour); w.Write(s.Seconds);
        });
        public static CoachStatusInfo ReadCoachStatus(BinaryReader r) => new CoachStatusInfo
        {
            Phase = (CoachPhase)r.ReadByte(), Note = ReadString(r, 4096) ?? "", Progress = ReadString(r, 4096) ?? "", Error = ReadString(r, 16384) ?? "",
            NewBot = ReadBotEntry(r), RewritesLeft = r.ReadInt32(), RewritesPerHour = r.ReadInt32(), Seconds = r.ReadSingle(),
        };

        public static byte[] RoundReveal(RoundRevealInfo v) => Build(MsgType.RoundReveal, w =>
        {
            w.Write(v.Round); w.Write(v.Entries.Count);
            foreach (RevealEntry e in v.Entries)
            {
                w.Write(e.Robot); WriteString(w, e.Player); WriteString(w, e.Note); WriteString(w, e.Changes);
                WriteString(w, e.OldName); WriteString(w, e.NewName); WriteString(w, e.OldCode); WriteString(w, e.NewCode);
            }
        });
        public static RoundRevealInfo ReadRoundReveal(BinaryReader r)
        {
            var v = new RoundRevealInfo { Round = r.ReadInt32() };
            int n = ReadCount(r, 8);
            for (int i = 0; i < n; i++)
                v.Entries.Add(new RevealEntry
                {
                    Robot = r.ReadInt32(), Player = ReadString(r, 64) ?? "", Note = ReadString(r, 4096) ?? "", Changes = ReadString(r, 8192) ?? "",
                    OldName = ReadString(r, 64) ?? "", NewName = ReadString(r, 64) ?? "",
                    OldCode = ReadString(r, OnlineCoaching.MaxCodeChars) ?? "", NewCode = ReadString(r, OnlineCoaching.MaxCodeChars) ?? "",
                });
            return v;
        }

        public static byte[] BotCode(BotCodeInfo c) => Build(MsgType.BotCode, w =>
        {
            WriteString(w, c.Id); WriteString(w, c.Name); WriteString(w, c.Code); WriteString(w, c.ParentName); WriteString(w, c.ParentCode); WriteString(w, c.Error);
        });
        public static BotCodeInfo ReadBotCode(BinaryReader r) => new BotCodeInfo
        {
            Id = ReadString(r, 128) ?? "", Name = ReadString(r, 64) ?? "", Code = ReadString(r, OnlineCoaching.MaxCodeChars) ?? "",
            ParentName = ReadString(r, 64) ?? "", ParentCode = ReadString(r, OnlineCoaching.MaxCodeChars) ?? "", Error = ReadString(r, 4096) ?? "",
        };

        public static byte[] OrderReply(OrderReplyInfo o) => Build(MsgType.OrderReply, w =>
        {
            w.Write(o.Ok); w.Write(o.Robot); WriteString(w, o.Reply); WriteString(w, o.Error); WriteString(w, o.Summary); WriteString(w, o.Words);
            w.Write(o.Cooldown); w.Write(o.OrdersLeft); w.Write(o.Milliseconds);
        });
        public static OrderReplyInfo ReadOrderReply(BinaryReader r) => new OrderReplyInfo
        {
            Ok = r.ReadBoolean(), Robot = r.ReadInt32(), Reply = ReadString(r) ?? "", Error = ReadString(r) ?? "", Summary = ReadString(r) ?? "",
            Words = ReadString(r) ?? "", Cooldown = r.ReadSingle(), OrdersLeft = r.ReadInt32(), Milliseconds = r.ReadInt32(),
        };

        public static byte[] PlayerStatus(PlayerStatusInfo s) => Build(MsgType.PlayerStatus, w =>
        {
            w.Write(s.Robot); w.Write(s.SlowMoLeft); w.Write(s.SlowMoBudget); w.Write(s.OrdersLeft); w.Write(s.OrdersPerHour);
        });
        public static PlayerStatusInfo ReadPlayerStatus(BinaryReader r) => new PlayerStatusInfo
        {
            Robot = r.ReadInt32(), SlowMoLeft = r.ReadSingle(), SlowMoBudget = r.ReadSingle(), OrdersLeft = r.ReadInt32(), OrdersPerHour = r.ReadInt32(),
        };

        public static byte[] SlowMoState(SlowMoInfo s) => Build(MsgType.SlowMoState, w => { w.Write(s.On); w.Write(s.Factor); WriteString(w, s.Who); });
        public static SlowMoInfo ReadSlowMoState(BinaryReader r) => new SlowMoInfo { On = r.ReadBoolean(), Factor = r.ReadSingle(), Who = ReadString(r) ?? "" };

        public static byte[] MatchOrders(IReadOnlyList<OrderLogEntry> log) => Build(MsgType.MatchOrders, w =>
        {
            w.Write(log.Count);
            foreach (OrderLogEntry e in log)
            {
                w.Write(e.Time); w.Write(e.Robot); WriteString(w, e.Player); WriteString(w, e.Words); WriteString(w, e.Summary); WriteString(w, e.Reply);
                w.Write(e.Tick); w.Write((byte)e.Kind); w.Write(e.Code);
            }
        });
        public static List<OrderLogEntry> ReadMatchOrders(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 10000) throw new InvalidDataException("bad order log");
            var list = new List<OrderLogEntry>(n);
            for (int i = 0; i < n; i++)
                list.Add(new OrderLogEntry
                {
                    Time = r.ReadSingle(), Robot = r.ReadInt32(), Player = ReadString(r) ?? "", Words = ReadString(r) ?? "",
                    Summary = ReadString(r) ?? "", Reply = ReadString(r) ?? "", Tick = r.ReadInt32(), Kind = (OrderLogKind)r.ReadByte(), Code = r.ReadInt32(),
                });
            return list;
        }

        public static byte[] Welcome(int clientId, bool signedIn, string userId, string name, string arenaSettings = "", string salvoSettings = "", string punchSettings = "") => Build(MsgType.Welcome, w =>
        {
            w.Write(clientId); w.Write(ProtocolVersion); w.Write(signedIn); WriteString(w, userId); WriteString(w, name);
            WriteString(w, arenaSettings); WriteString(w, salvoSettings); WriteString(w, punchSettings);
        });
        public static byte[] Error(string text) => Build(MsgType.Error, w => WriteString(w, text));
        public static byte[] RoomState(RoomStateInfo r) => Build(MsgType.RoomState, w => Write(w, r));
        public static byte[] RoomList(IReadOnlyList<RoomInfo> rooms) => Build(MsgType.RoomList, w =>
        {
            w.Write(rooms.Count);
            foreach (RoomInfo r in rooms) Write(w, r);
        });
        public static byte[] MatchStart(MatchStartInfo m) => Build(MsgType.MatchStart, w => Write(w, m));
        public static byte[] FrameMessage(Frame f) => Build(MsgType.Frame, w => Write(w, f));
        public static byte[] MatchEnd(MatchEndInfo e) => Build(MsgType.MatchEnd, w =>
        {
            w.Write(e.Winner); WriteString(w, e.Reason); w.Write(e.Ticks); w.Write(e.StateHash);
        });

        public static MsgType TypeOf(byte[] msg) => (MsgType)msg[0];

        /// <summary>A reader positioned after the kind byte.</summary>
        public static BinaryReader Body(byte[] msg, int length = -1)
        {
            var r = new BinaryReader(new MemoryStream(msg, 1, (length < 0 ? msg.Length : length) - 1, false), Encoding.UTF8);
            return r;
        }

        // ------------------------------------------------------------------ fields

        public static void WriteString(BinaryWriter w, string s)
        {
            if (s == null) { w.Write(false); return; }
            w.Write(true); w.Write(s);
        }

        public static string ReadString(BinaryReader r, int maxLength = 4096)
        {
            if (!r.ReadBoolean()) return null;
            string s = r.ReadString();
            if (s.Length > maxLength) throw new InvalidDataException("string too long");
            return s;
        }

        private static void Write(BinaryWriter w, Vec2 v) { w.Write(v.X); w.Write(v.Y); }
        private static Vec2 ReadVec(BinaryReader r) => new Vec2(r.ReadSingle(), r.ReadSingle());

        private static int ReadCount(BinaryReader r, int max)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > max) throw new InvalidDataException("bad count");
            return n;
        }

        public static void Write(BinaryWriter w, MatchSettings s)
        {
            WriteString(w, s.RoomName); w.Write(s.Arena); w.Write(s.Seed);
            w.Write(s.Bots.Length); foreach (string b in s.Bots) WriteString(w, b);
            w.Write(s.Teams); w.Write(s.Drones); w.Write(s.RadarThroughCover); w.Write(s.RadarMoving); w.Write(s.RadarStill); w.Write(s.Speed);
            w.Write(s.Abilities?.Length ?? 0); if (s.Abilities != null) foreach (AbilityType a in s.Abilities) w.Write((byte)a);
            w.Write(s.Cpu?.Length ?? 0); if (s.Cpu != null) foreach (bool c in s.Cpu) w.Write(c);
        }

        public static MatchSettings ReadSettings(BinaryReader r)
        {
            var s = new MatchSettings { RoomName = ReadString(r, 64) ?? "", Arena = r.ReadInt32(), Seed = r.ReadInt32() };
            s.Bots = new string[ReadCount(r, 8)];
            for (int i = 0; i < s.Bots.Length; i++) s.Bots[i] = ReadString(r, 64);
            s.Teams = r.ReadBoolean(); s.Drones = r.ReadInt32(); s.RadarThroughCover = r.ReadBoolean();
            s.RadarMoving = r.ReadSingle(); s.RadarStill = r.ReadSingle(); s.Speed = r.ReadSingle();
            int na = ReadCount(r, 8);
            s.Abilities = na == 0 ? null : new AbilityType[na];
            for (int i = 0; i < na; i++) s.Abilities[i] = (AbilityType)r.ReadByte();
            int nc = ReadCount(r, 8);
            s.Cpu = nc == 0 ? null : new bool[nc];
            for (int i = 0; i < nc; i++) s.Cpu[i] = r.ReadBoolean();
            return s;
        }

        public sealed class WelcomeInfo { public int ClientId, Protocol; public bool SignedIn; public string UserId, Name, ArenaSettings = "", SalvoSettings = "", PunchSettings = ""; }

        /// <summary>The longest settings text a Welcome may carry (every arena setting is about 6,000 characters).</summary>
        public const int MaxSettingsText = 65536;

        public static WelcomeInfo ReadWelcome(BinaryReader r)
        {
            var i = new WelcomeInfo { ClientId = r.ReadInt32(), Protocol = r.ReadInt32(), SignedIn = r.ReadBoolean(), UserId = ReadString(r), Name = ReadString(r) };
            // Older servers stop here (a protocol mismatch the game reports anyway).
            if (i.Protocol >= 8 && r.BaseStream.Position < r.BaseStream.Length) { i.ArenaSettings = ReadString(r, MaxSettingsText) ?? ""; i.SalvoSettings = ReadString(r, MaxSettingsText) ?? ""; }
            if (i.Protocol >= 9 && r.BaseStream.Position < r.BaseStream.Length) i.PunchSettings = ReadString(r, MaxSettingsText) ?? "";
            return i;
        }

        public static void Write(BinaryWriter w, RoomInfo i)
        {
            WriteString(w, i.Id); WriteString(w, i.Name); w.Write(i.State); w.Write(i.Robots); w.Write(i.Humans); w.Write(i.Watchers);
            w.Write(i.Teams); w.Write(i.Drones); WriteString(w, i.HostName); w.Write((byte)i.Mode);
        }

        public static RoomInfo ReadRoom(BinaryReader r) => new RoomInfo
        {
            Id = ReadString(r), Name = ReadString(r), State = r.ReadByte(), Robots = r.ReadInt32(), Humans = r.ReadInt32(), Watchers = r.ReadInt32(),
            Teams = r.ReadBoolean(), Drones = r.ReadInt32(), HostName = ReadString(r) ?? "", Mode = (GameMode)r.ReadByte(),
        };

        public static void Write(BinaryWriter w, RoomConfig c)
        {
            WriteString(w, c.Name); w.Write(c.Robots); w.Write(c.Teams); w.Write(c.Arena); w.Write(c.Drones);
            w.Write(c.RadarThroughCover); w.Write(c.RadarMoving); w.Write(c.RadarStill); w.Write(c.Speed); w.Write(c.BestOf); w.Write((byte)c.Mode); w.Write(c.Title); w.Write(c.Skill);
        }

        public static RoomConfig ReadConfig(BinaryReader r) => new RoomConfig
        {
            Name = ReadString(r, 64) ?? "", Robots = r.ReadInt32(), Teams = r.ReadBoolean(), Arena = r.ReadInt32(), Drones = r.ReadInt32(),
            RadarThroughCover = r.ReadBoolean(), RadarMoving = r.ReadSingle(), RadarStill = r.ReadSingle(), Speed = r.ReadSingle(), BestOf = r.ReadInt32(), Mode = (GameMode)r.ReadByte(), Title = r.ReadBoolean(), Skill = r.ReadByte(),
        };

        public static void Write(BinaryWriter w, RoomStateInfo s)
        {
            WriteString(w, s.Id); Write(w, s.Config); w.Write(s.State); WriteString(w, s.HostUserId);
            w.Write(s.Seats.Length);
            foreach (SeatInfo seat in s.Seats)
            {
                WriteString(w, seat.UserId); WriteString(w, seat.Name); WriteString(w, seat.Bot); WriteString(w, seat.BotName); w.Write((byte)seat.Coach);
                w.Write(seat.Ready); w.Write(seat.Connected); w.Write(seat.Rematch); w.Write((byte)seat.Ability);
            }
            w.Write(s.Watchers); w.Write(s.LastWinner); WriteString(w, s.LastReason); WriteString(w, s.LastWinnerName);
            SeriesInfo x = s.Series ?? new SeriesInfo();
            w.Write(x.BestOf); w.Write(x.Round); w.Write((byte)x.Phase); w.Write(x.SecondsLeft);
            w.Write(x.Wins.Length); foreach (int v in x.Wins) w.Write(v);
            w.Write(x.RoundWinners.Length); foreach (int v in x.RoundWinners) w.Write(v);
            w.Write(x.Winner);
        }

        public static RoomStateInfo ReadRoomState(BinaryReader r)
        {
            var s = new RoomStateInfo { Id = ReadString(r), Config = ReadConfig(r), State = r.ReadByte(), HostUserId = ReadString(r) };
            s.Seats = new SeatInfo[ReadCount(r, 8)];
            for (int i = 0; i < s.Seats.Length; i++)
                s.Seats[i] = new SeatInfo
                {
                    UserId = ReadString(r), Name = ReadString(r) ?? "", Bot = ReadString(r) ?? "", BotName = ReadString(r) ?? "", Coach = (CoachPhase)r.ReadByte(),
                    Ready = r.ReadBoolean(), Connected = r.ReadBoolean(), Rematch = r.ReadBoolean(), Ability = (AbilityType)r.ReadByte(),
                };
            s.Watchers = r.ReadInt32(); s.LastWinner = r.ReadInt32(); s.LastReason = ReadString(r) ?? ""; s.LastWinnerName = ReadString(r) ?? "";
            var x = new SeriesInfo { BestOf = r.ReadInt32(), Round = r.ReadInt32(), Phase = (SeriesPhase)r.ReadByte(), SecondsLeft = r.ReadSingle() };
            x.Wins = new int[ReadCount(r, 8)];
            for (int i = 0; i < x.Wins.Length; i++) x.Wins[i] = r.ReadInt32();
            x.RoundWinners = new int[ReadCount(r, 16)];
            for (int i = 0; i < x.RoundWinners.Length; i++) x.RoundWinners[i] = r.ReadInt32();
            x.Winner = r.ReadInt32();
            s.Series = x;
            return s;
        }

        public static List<RoomInfo> ReadRoomList(BinaryReader r)
        {
            int n = ReadCount(r, 10000);
            var list = new List<RoomInfo>(n);
            for (int i = 0; i < n; i++) list.Add(ReadRoom(r));
            return list;
        }

        public static void Write(BinaryWriter w, MatchStartInfo m)
        {
            WriteString(w, m.RoomId); Write(w, m.Settings);
            w.Write(m.Names.Length);
            for (int i = 0; i < m.Names.Length; i++)
            {
                WriteString(w, m.Names[i]); w.Write((byte)m.Chassis[i]); w.Write((byte)m.Teams[i]);
                WriteString(w, m.Owners != null && i < m.Owners.Length ? m.Owners[i] : null);
            }
        }

        public static MatchStartInfo ReadMatchStart(BinaryReader r)
        {
            var m = new MatchStartInfo { RoomId = ReadString(r), Settings = ReadSettings(r) };
            int n = ReadCount(r, 8);
            m.Names = new string[n]; m.Chassis = new ChassisType[n]; m.Teams = new int[n]; m.Owners = new string[n];
            for (int i = 0; i < n; i++) { m.Names[i] = ReadString(r); m.Chassis[i] = (ChassisType)r.ReadByte(); m.Teams[i] = r.ReadByte(); m.Owners[i] = ReadString(r); }
            return m;
        }

        public static MatchEndInfo ReadMatchEnd(BinaryReader r) => new MatchEndInfo
        {
            Winner = r.ReadInt32(), Reason = ReadString(r), Ticks = r.ReadInt32(), StateHash = r.ReadUInt64(),
        };

        public static void Write(BinaryWriter w, Frame f)
        {
            w.Write(f.Tick);
            w.Write((byte)f.Robots.Length);
            foreach (RobotState s in f.Robots)
            {
                Write(w, s.Position);
                w.Write(s.Heading); w.Write(s.Speed); w.Write(s.Turret); w.Write(s.Radar); w.Write(s.RadarRange); w.Write(s.Energy); w.Write(s.Integrity); w.Write(s.StillUpClose);
                w.Write((byte)((s.Alive ? 1 : 0) | (s.CanMove ? 2 : 0) | (s.SittingDuck ? 4 : 0) | (s.AbilityUsed ? 8 : 0)));
                w.Write(s.Repairing);
                for (int p = 0; p < Robot.PartCount; p++) { w.Write(s.PartHealth[p]); w.Write(s.PartArmor[p]); }
                w.Write((byte)s.Ability); w.Write(s.AbilityTicks);
            }
            w.Write((ushort)f.Projectiles.Length);
            foreach (ProjectileState p in f.Projectiles) { w.Write(p.Owner); w.Write((byte)p.Weapon); Write(w, p.Position); Write(w, p.Velocity); }
            w.Write((ushort)f.Pickups.Length);
            foreach (PickupState p in f.Pickups) { Write(w, p.Position); w.Write(p.Energy); }
            w.Write((byte)f.Drones.Length);
            foreach (DroneState d in f.Drones)
            {
                w.Write(d.Id); Write(w, d.Position); Write(w, d.Velocity); w.Write(d.GunHeading); w.Write(d.Health); w.Write(d.MaxHealth); w.Write(d.Target);
                w.Write(d.Owner); if (d.Owner >= 0) w.Write(d.ExpireTick);
            }
            WriteCover(w, f.Cover, f.CoverFull);
            w.Write((byte)f.Tactics.Length);
            foreach (TacticsState t in f.Tactics)
            {
                w.Write((byte)((int)t.Energy | (t.DroneCalled ? 8 : 0) | (t.SlowTicks > 0 ? 16 : 0))); w.Write(t.MinesLeft);
                if (t.SlowTicks > 0) w.Write(t.SlowTicks);
            }
            w.Write((ushort)f.Mines.Length);
            foreach (MineState k in f.Mines) { w.Write(k.Id); w.Write(k.Owner); Write(w, k.Position); w.Write(k.Armed); w.Write(k.RevealedTo); }
            ZoneState z = f.Zone ?? new ZoneState();
            w.Write(z.Active);
            if (z.Active) { Write(w, z.Center); w.Write(z.Radius); w.Write(z.NextMoveTick); w.Write(z.Spots); w.Write(z.Holder); w.Write(z.Contested); }
            w.Write((byte)z.HoldTicks.Length);
            foreach (int h in z.HoldTicks) w.Write(h);
            w.Write((ushort)f.Events.Length);
            foreach (SimEvent e in f.Events) Write(w, e);
        }

        // Cover: chunk count, the health of a whole chunk, then 2 bits per chunk (0 = whole, 1 = gone, 2 = damaged),
        // four chunks to a byte, then the exact health of each damaged chunk in order. Exact both ways, and short:
        // most chunks are whole or gone.
        private static int CoverCode(float health, float full) =>
            BitConverter.SingleToInt32Bits(health) == BitConverter.SingleToInt32Bits(full) ? 0 : BitConverter.SingleToInt32Bits(health) == 0 ? 1 : 2;

        private static void WriteCover(BinaryWriter w, float[] cover, float full)
        {
            w.Write((ushort)cover.Length);
            if (cover.Length == 0) return;
            w.Write(full);
            for (int i = 0; i < cover.Length; i += 4)
            {
                int b = 0;
                for (int k = 0; k < 4 && i + k < cover.Length; k++) b |= CoverCode(cover[i + k], full) << (k * 2);
                w.Write((byte)b);
            }
            foreach (float h in cover) if (CoverCode(h, full) == 2) w.Write(h);
        }

        private static void ReadCover(BinaryReader r, Frame f)
        {
            int n = r.ReadUInt16();
            f.Cover = new float[n];
            if (n == 0) return;
            f.CoverFull = r.ReadSingle();
            var codes = new byte[(n + 3) / 4];
            for (int i = 0; i < codes.Length; i++) codes[i] = r.ReadByte();
            for (int i = 0; i < n; i++)
            {
                int code = (codes[i / 4] >> (i % 4 * 2)) & 3;
                f.Cover[i] = code == 0 ? f.CoverFull : code == 1 ? 0f : r.ReadSingle();
            }
        }

        public static Frame ReadFrame(BinaryReader r)
        {
            var f = new Frame { Tick = r.ReadInt32() };
            f.Robots = new RobotState[r.ReadByte()];
            for (int i = 0; i < f.Robots.Length; i++)
            {
                var s = new RobotState
                {
                    Position = ReadVec(r), Heading = r.ReadSingle(), Speed = r.ReadSingle(), Turret = r.ReadSingle(), Radar = r.ReadSingle(),
                    RadarRange = r.ReadSingle(), Energy = r.ReadSingle(), Integrity = r.ReadSingle(), StillUpClose = r.ReadSingle(),
                };
                byte flags = r.ReadByte();
                s.Alive = (flags & 1) != 0; s.CanMove = (flags & 2) != 0; s.SittingDuck = (flags & 4) != 0; s.AbilityUsed = (flags & 8) != 0;
                s.Repairing = r.ReadSByte();
                s.PartHealth = new float[Robot.PartCount]; s.PartArmor = new float[Robot.PartCount];
                for (int p = 0; p < Robot.PartCount; p++) { s.PartHealth[p] = r.ReadSingle(); s.PartArmor[p] = r.ReadSingle(); }
                s.Ability = (AbilityType)r.ReadByte(); s.AbilityTicks = r.ReadUInt16();
                f.Robots[i] = s;
            }
            f.Projectiles = new ProjectileState[r.ReadUInt16()];
            for (int i = 0; i < f.Projectiles.Length; i++)
                f.Projectiles[i] = new ProjectileState { Owner = r.ReadSByte(), Weapon = (WeaponType)r.ReadByte(), Position = ReadVec(r), Velocity = ReadVec(r) };
            f.Pickups = new PickupState[r.ReadUInt16()];
            for (int i = 0; i < f.Pickups.Length; i++) f.Pickups[i] = new PickupState { Position = ReadVec(r), Energy = r.ReadSingle() };
            f.Drones = new DroneState[r.ReadByte()];
            for (int i = 0; i < f.Drones.Length; i++)
            {
                var d = new DroneState
                {
                    Id = r.ReadInt32(), Position = ReadVec(r), Velocity = ReadVec(r), GunHeading = r.ReadSingle(),
                    Health = r.ReadSingle(), MaxHealth = r.ReadSingle(), Target = r.ReadSByte(), Owner = r.ReadSByte(),
                };
                if (d.Owner >= 0) d.ExpireTick = r.ReadInt32();
                f.Drones[i] = d;
            }
            ReadCover(r, f);
            f.Tactics = new TacticsState[r.ReadByte()];
            for (int i = 0; i < f.Tactics.Length; i++)
            {
                byte b = r.ReadByte();
                var t = new TacticsState { Energy = (EnergyMode)(b & 7), DroneCalled = (b & 8) != 0, MinesLeft = r.ReadSByte() };
                if ((b & 16) != 0) t.SlowTicks = r.ReadUInt16();
                f.Tactics[i] = t;
            }
            f.Mines = new MineState[r.ReadUInt16()];
            for (int i = 0; i < f.Mines.Length; i++)
                f.Mines[i] = new MineState { Id = r.ReadInt32(), Owner = r.ReadSByte(), Position = ReadVec(r), Armed = r.ReadBoolean(), RevealedTo = r.ReadByte() };
            var z = new ZoneState { Active = r.ReadBoolean() };
            if (z.Active) { z.Center = ReadVec(r); z.Radius = r.ReadSingle(); z.NextMoveTick = r.ReadInt32(); z.Spots = r.ReadInt32(); z.Holder = r.ReadSByte(); z.Contested = r.ReadBoolean(); }
            z.HoldTicks = new int[r.ReadByte()];
            for (int i = 0; i < z.HoldTicks.Length; i++) z.HoldTicks[i] = r.ReadInt32();
            f.Zone = z;
            f.Events = new SimEvent[r.ReadUInt16()];
            for (int i = 0; i < f.Events.Length; i++) f.Events[i] = ReadEvent(r);
            return f;
        }

        public static void Write(BinaryWriter w, SimEvent e)
        {
            w.Write(e.Tick); w.Write((byte)e.Type); w.Write((sbyte)e.Robot); w.Write((sbyte)e.OtherRobot);
            w.Write((byte)e.Part); w.Write((byte)e.Weapon); w.Write(e.Value); w.Write(e.Value2); Write(w, e.Position);
            WriteString(w, e.Text); WriteString(w, e.Text2);
        }

        public static SimEvent ReadEvent(BinaryReader r) => new SimEvent
        {
            Tick = r.ReadInt32(), Type = (SimEventType)r.ReadByte(), Robot = r.ReadSByte(), OtherRobot = r.ReadSByte(),
            Part = (PartId)r.ReadByte(), Weapon = (WeaponType)r.ReadByte(), Value = r.ReadSingle(), Value2 = r.ReadSingle(),
            Position = ReadVec(r), Text = ReadString(r, 1 << 16), Text2 = ReadString(r, 1 << 16),
        };
    }
}
