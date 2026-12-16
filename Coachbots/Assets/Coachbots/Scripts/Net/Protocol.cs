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
        Hello = 1,       // string name
        ListRooms = 2,
        CreateRoom = 3,  // MatchSettings (the creator watches the room)
        Watch = 4,       // string roomId
        StartMatch = 5,  // (the room the client is in)
        Leave = 6,

        // server -> client
        Welcome = 101,   // int clientId, int protocol version
        RoomList = 102,  // RoomInfo[]
        RoomJoined = 103,// RoomInfo
        MatchStart = 104,// MatchSettings (resolved), robot names, chassis, teams
        Frame = 105,     // Frame
        MatchEnd = 106,  // MatchEndInfo
        Error = 107,     // string
    }

    public sealed class RoomInfo
    {
        public string Id = "";
        public string Name = "";
        /// <summary>0 waiting, 1 playing, 2 finished.</summary>
        public byte State;
        public int Robots;
        public int Watchers;
        public bool Teams;
        public int Drones;
    }

    public sealed class MatchStartInfo
    {
        public string RoomId = "";
        public MatchSettings Settings = new MatchSettings();
        public string[] Names = Array.Empty<string>();
        public ChassisType[] Chassis = Array.Empty<ChassisType>();
        public int[] Teams = Array.Empty<int>();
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
        public const int ProtocolVersion = 1;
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

        public static byte[] Hello(string name) => Build(MsgType.Hello, w => WriteString(w, name));
        public static byte[] ListRooms() => Build(MsgType.ListRooms);
        public static byte[] CreateRoom(MatchSettings s) => Build(MsgType.CreateRoom, w => Write(w, s));
        public static byte[] Watch(string roomId) => Build(MsgType.Watch, w => WriteString(w, roomId));
        public static byte[] StartMatch() => Build(MsgType.StartMatch);
        public static byte[] Leave() => Build(MsgType.Leave);

        public static byte[] Welcome(int clientId) => Build(MsgType.Welcome, w => { w.Write(clientId); w.Write(ProtocolVersion); });
        public static byte[] Error(string text) => Build(MsgType.Error, w => WriteString(w, text));
        public static byte[] RoomJoined(RoomInfo r) => Build(MsgType.RoomJoined, w => Write(w, r));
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

        public static void Write(BinaryWriter w, RoomInfo i)
        {
            WriteString(w, i.Id); WriteString(w, i.Name); w.Write(i.State); w.Write(i.Robots); w.Write(i.Watchers); w.Write(i.Teams); w.Write(i.Drones);
        }

        public static RoomInfo ReadRoom(BinaryReader r) => new RoomInfo
        {
            Id = ReadString(r), Name = ReadString(r), State = r.ReadByte(), Robots = r.ReadInt32(), Watchers = r.ReadInt32(),
            Teams = r.ReadBoolean(), Drones = r.ReadInt32(),
        };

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
            for (int i = 0; i < m.Names.Length; i++) { WriteString(w, m.Names[i]); w.Write((byte)m.Chassis[i]); w.Write((byte)m.Teams[i]); }
        }

        public static MatchStartInfo ReadMatchStart(BinaryReader r)
        {
            var m = new MatchStartInfo { RoomId = ReadString(r), Settings = ReadSettings(r) };
            int n = ReadCount(r, 8);
            m.Names = new string[n]; m.Chassis = new ChassisType[n]; m.Teams = new int[n];
            for (int i = 0; i < n; i++) { m.Names[i] = ReadString(r); m.Chassis[i] = (ChassisType)r.ReadByte(); m.Teams[i] = r.ReadByte(); }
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
