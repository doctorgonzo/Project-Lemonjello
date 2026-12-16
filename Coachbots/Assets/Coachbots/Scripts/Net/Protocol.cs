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

    /// <summary>One order given during a match, revealed to everyone after it ends.</summary>
    public sealed class OrderLogEntry
    {
        public float Time;
        public int Robot;
        public string Player = "";
        public string Words = "";
        public string Summary = "";
        public string Reply = "";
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
    }

    /// <summary>A room's rules, set by its host. Turned into <see cref="MatchSettings"/> when a match starts.</summary>
    public sealed class RoomConfig
    {
        public string Name = "";
        public int Robots = 2;
        public bool Teams;
        /// <summary>Index into ArenaLayouts.All, or -1 for a random arena each match.</summary>
        public int Arena = -1;
        public int Drones;
        public bool RadarThroughCover = true;
        public float RadarMoving = 0.9375f;
        public float RadarStill = 1f;
        /// <summary>Playback speed; above 1 only on a server started for tests.</summary>
        public float Speed = 1f;

        public RoomConfig Clone() => (RoomConfig)MemberwiseClone();
    }

    public sealed class SeatInfo
    {
        /// <summary>The person in this seat, or null when an AI bot will fill it.</summary>
        public string UserId;
        public string Name = "";
        /// <summary>Their sample bot, or "" for random.</summary>
        public string Bot = "";
        public bool Ready;
        /// <summary>The seat's person is connected (a seat stays theirs through a match if they drop).</summary>
        public bool Connected;
        public bool Taken => UserId != null;
    }

    /// <summary>Everything a client needs to draw a room screen.</summary>
    public sealed class RoomStateInfo
    {
        public string Id = "";
        public RoomConfig Config = new RoomConfig();
        /// <summary>0 waiting, 1 playing.</summary>
        public byte State;
        public string HostUserId;
        public SeatInfo[] Seats = Array.Empty<SeatInfo>();
        public int Watchers;
        /// <summary>The last match's winner (team), -1 for a draw, -2 when no match has been played yet.</summary>
        public int LastWinner = -2;
        public string LastReason = "";
        public string LastWinnerName = "";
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
    }

    /// <summary>One snapshot of the whole match, plus the events since the previous frame.</summary>
    public sealed class Frame
    {
        public int Tick;
        public RobotState[] Robots = Array.Empty<RobotState>();
        public ProjectileState[] Projectiles = Array.Empty<ProjectileState>();
        public PickupState[] Pickups = Array.Empty<PickupState>();
        public DroneState[] Drones = Array.Empty<DroneState>();
        public SimEvent[] Events = Array.Empty<SimEvent>();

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
                    Health = d.Health, MaxHealth = d.MaxHealth, Target = (sbyte)d.Target,
                };
            }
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
        public const int ProtocolVersion = 3;
        /// <summary>Largest message a client may send; anything bigger is refused.</summary>
        public const int MaxClientMessage = 16 * 1024;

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
                    Summary = ReadString(r) ?? "", Reply = ReadString(r) ?? "",
                });
            return list;
        }

        public static byte[] Welcome(int clientId, bool signedIn, string userId, string name) => Build(MsgType.Welcome, w =>
        {
            w.Write(clientId); w.Write(ProtocolVersion); w.Write(signedIn); WriteString(w, userId); WriteString(w, name);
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
        }

        public static MatchSettings ReadSettings(BinaryReader r)
        {
            var s = new MatchSettings { RoomName = ReadString(r, 64) ?? "", Arena = r.ReadInt32(), Seed = r.ReadInt32() };
            s.Bots = new string[ReadCount(r, 8)];
            for (int i = 0; i < s.Bots.Length; i++) s.Bots[i] = ReadString(r, 64);
            s.Teams = r.ReadBoolean(); s.Drones = r.ReadInt32(); s.RadarThroughCover = r.ReadBoolean();
            s.RadarMoving = r.ReadSingle(); s.RadarStill = r.ReadSingle(); s.Speed = r.ReadSingle();
            return s;
        }

        public sealed class WelcomeInfo { public int ClientId, Protocol; public bool SignedIn; public string UserId, Name; }

        public static WelcomeInfo ReadWelcome(BinaryReader r) => new WelcomeInfo
        {
            ClientId = r.ReadInt32(), Protocol = r.ReadInt32(), SignedIn = r.ReadBoolean(), UserId = ReadString(r), Name = ReadString(r),
        };

        public static void Write(BinaryWriter w, RoomInfo i)
        {
            WriteString(w, i.Id); WriteString(w, i.Name); w.Write(i.State); w.Write(i.Robots); w.Write(i.Humans); w.Write(i.Watchers);
            w.Write(i.Teams); w.Write(i.Drones); WriteString(w, i.HostName);
        }

        public static RoomInfo ReadRoom(BinaryReader r) => new RoomInfo
        {
            Id = ReadString(r), Name = ReadString(r), State = r.ReadByte(), Robots = r.ReadInt32(), Humans = r.ReadInt32(), Watchers = r.ReadInt32(),
            Teams = r.ReadBoolean(), Drones = r.ReadInt32(), HostName = ReadString(r) ?? "",
        };

        public static void Write(BinaryWriter w, RoomConfig c)
        {
            WriteString(w, c.Name); w.Write(c.Robots); w.Write(c.Teams); w.Write(c.Arena); w.Write(c.Drones);
            w.Write(c.RadarThroughCover); w.Write(c.RadarMoving); w.Write(c.RadarStill); w.Write(c.Speed);
        }

        public static RoomConfig ReadConfig(BinaryReader r) => new RoomConfig
        {
            Name = ReadString(r, 64) ?? "", Robots = r.ReadInt32(), Teams = r.ReadBoolean(), Arena = r.ReadInt32(), Drones = r.ReadInt32(),
            RadarThroughCover = r.ReadBoolean(), RadarMoving = r.ReadSingle(), RadarStill = r.ReadSingle(), Speed = r.ReadSingle(),
        };

        public static void Write(BinaryWriter w, RoomStateInfo s)
        {
            WriteString(w, s.Id); Write(w, s.Config); w.Write(s.State); WriteString(w, s.HostUserId);
            w.Write(s.Seats.Length);
            foreach (SeatInfo seat in s.Seats)
            {
                WriteString(w, seat.UserId); WriteString(w, seat.Name); WriteString(w, seat.Bot); w.Write(seat.Ready); w.Write(seat.Connected);
            }
            w.Write(s.Watchers); w.Write(s.LastWinner); WriteString(w, s.LastReason); WriteString(w, s.LastWinnerName);
        }

        public static RoomStateInfo ReadRoomState(BinaryReader r)
        {
            var s = new RoomStateInfo { Id = ReadString(r), Config = ReadConfig(r), State = r.ReadByte(), HostUserId = ReadString(r) };
            s.Seats = new SeatInfo[ReadCount(r, 8)];
            for (int i = 0; i < s.Seats.Length; i++)
                s.Seats[i] = new SeatInfo { UserId = ReadString(r), Name = ReadString(r) ?? "", Bot = ReadString(r) ?? "", Ready = r.ReadBoolean(), Connected = r.ReadBoolean() };
            s.Watchers = r.ReadInt32(); s.LastWinner = r.ReadInt32(); s.LastReason = ReadString(r) ?? ""; s.LastWinnerName = ReadString(r) ?? "";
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
                w.Write((byte)((s.Alive ? 1 : 0) | (s.CanMove ? 2 : 0) | (s.SittingDuck ? 4 : 0)));
                w.Write(s.Repairing);
                for (int p = 0; p < Robot.PartCount; p++) { w.Write(s.PartHealth[p]); w.Write(s.PartArmor[p]); }
            }
            w.Write((ushort)f.Projectiles.Length);
            foreach (ProjectileState p in f.Projectiles) { w.Write(p.Owner); w.Write((byte)p.Weapon); Write(w, p.Position); Write(w, p.Velocity); }
            w.Write((ushort)f.Pickups.Length);
            foreach (PickupState p in f.Pickups) { Write(w, p.Position); w.Write(p.Energy); }
            w.Write((byte)f.Drones.Length);
            foreach (DroneState d in f.Drones)
            {
                w.Write(d.Id); Write(w, d.Position); Write(w, d.Velocity); w.Write(d.GunHeading); w.Write(d.Health); w.Write(d.MaxHealth); w.Write(d.Target);
            }
            w.Write((ushort)f.Events.Length);
            foreach (SimEvent e in f.Events) Write(w, e);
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
                s.Alive = (flags & 1) != 0; s.CanMove = (flags & 2) != 0; s.SittingDuck = (flags & 4) != 0;
                s.Repairing = r.ReadSByte();
                s.PartHealth = new float[Robot.PartCount]; s.PartArmor = new float[Robot.PartCount];
                for (int p = 0; p < Robot.PartCount; p++) { s.PartHealth[p] = r.ReadSingle(); s.PartArmor[p] = r.ReadSingle(); }
                f.Robots[i] = s;
            }
            f.Projectiles = new ProjectileState[r.ReadUInt16()];
            for (int i = 0; i < f.Projectiles.Length; i++)
                f.Projectiles[i] = new ProjectileState { Owner = r.ReadSByte(), Weapon = (WeaponType)r.ReadByte(), Position = ReadVec(r), Velocity = ReadVec(r) };
            f.Pickups = new PickupState[r.ReadUInt16()];
            for (int i = 0; i < f.Pickups.Length; i++) f.Pickups[i] = new PickupState { Position = ReadVec(r), Energy = r.ReadSingle() };
            f.Drones = new DroneState[r.ReadByte()];
            for (int i = 0; i < f.Drones.Length; i++)
                f.Drones[i] = new DroneState
                {
                    Id = r.ReadInt32(), Position = ReadVec(r), Velocity = ReadVec(r), GunHeading = r.ReadSingle(),
                    Health = r.ReadSingle(), MaxHealth = r.ReadSingle(), Target = r.ReadSByte(),
                };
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
