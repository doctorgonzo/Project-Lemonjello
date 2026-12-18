using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// SALVO on the game server: the room list (SALVO rooms only), a room's seats, and the series. Everything the server
    /// says arrives through Update; requests go out at once. Signing in happens in the arena's PLAY ONLINE: its session is
    /// handed over when SALVO opens (SalvoLaunch).
    /// </summary>
    public sealed class SalvoOnlineGame : SalvoGame
    {
        private NetClient _net;
        private readonly string _server, _token;
        private float _nextList;

        public bool Welcomed { get; private set; }
        public bool SignedIn { get; private set; }
        public string MyUserId { get; private set; }
        public string MyName { get; private set; } = "";
        public List<RoomInfo> Rooms { get; private set; } = new List<RoomInfo>();
        /// <summary>The room we're in, or null in the room list.</summary>
        public RoomStateInfo Room { get; private set; }
        /// <summary>Why the connection ended, or null while it's up.</summary>
        public string Failure => _net == null ? "not connected" : _net.Closed ? (_net.Failure ?? "disconnected") : null;
        public string Server => _server;

        public override bool Online => true;

        public SalvoOnlineGame(string serverBase, string token)
        {
            _server = serverBase; _token = token;
            _net = new NetClient(serverBase, token);
        }

        public void Reconnect()
        {
            _net?.Dispose();
            Welcomed = false; Room = null;
            Reset();
            _net = new NetClient(_server, _token);
        }

        public override void Dispose()
        {
            if (_net != null && _net.Connected) _net.Send(Codec.Leave());
            _net?.Dispose();
            _net = null;
        }

        private void Send(byte[] msg) { if (_net != null && _net.Connected) _net.Send(msg); }

        public override void Update(float now)
        {
            while (_net != null && _net.TryReceive(out byte[] msg))
            {
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.Welcome:
                    {
                        Codec.WelcomeInfo w = Codec.ReadWelcome(Codec.Body(msg));
                        Welcomed = true; SignedIn = w.SignedIn; MyUserId = w.SignedIn ? w.UserId : null; MyName = w.Name ?? "";
                        if (w.Protocol != Codec.ProtocolVersion) SetNote($"the server speaks protocol {w.Protocol}, this game {Codec.ProtocolVersion}: update one of them", now);
                        Send(Codec.ListRooms());
                        _nextList = now + 4f;
                        break;
                    }
                    case MsgType.RoomList:
                        Rooms = Codec.ReadRoomList(Codec.Body(msg)).FindAll(r => r.Mode == GameMode.Salvo);
                        break;
                    case MsgType.RoomState:
                    {
                        // A series starting (or a room just joined): nothing of the last one stays on screen.
                        RoomStateInfo next = Codec.ReadRoomState(Codec.Body(msg));
                        if (Room == null || Room.Id != next.Id || (Room.State == 0 && next.State == 1)) { Reset(); _resyncs = 0; }
                        Room = next;
                        break;
                    }
                    case MsgType.SalvoRound:
                    {
                        SalvoRoundStartInfo r = SalvoCodec.ReadRound(Codec.Body(msg));
                        if (r.Round != _syncRound) { _syncRound = r.Round; _resyncs = 0; }
                        OnRound(r);
                        break;
                    }
                    case MsgType.SalvoVolley: OnVolley(SalvoCodec.ReadVolley(Codec.Body(msg))); break;
                    case MsgType.SalvoState: State = SalvoCodec.ReadState(Codec.Body(msg)); _stateAt = now; break;
                    case MsgType.SalvoRadio: OnRadio(SalvoCodec.ReadRadio(Codec.Body(msg))); break;
                    case MsgType.Error: SetNote(Codec.ReadString(Codec.Body(msg)) ?? "", now); break;
                }
            }
            if (OutOfStep && _resyncs < MaxResyncs && now > _nextResync)
            {
                _resyncs++;
                _nextResync = now + 4f;
                SetNote("out of step with the server: catching up", now);
                Send(SalvoCodec.Resync());
            }
            if (Welcomed && Room == null && now > _nextList) { Send(Codec.ListRooms()); _nextList = now + 4f; }
        }

        // Our copy of the round ended a volley somewhere else than the server's: ask for the round again, a few times at most.
        private const int MaxResyncs = 3;
        private int _resyncs, _syncRound;
        private float _nextResync;
        /// <summary>The field on screen doesn't match the server's (until a resync puts it right).</summary>
        public bool OutOfStep => Room != null && Room.State == 1 && Mirror != null && Mirror.Desynced;

        private float _stateAt;
        /// <summary>Seconds left on the clock now (the state's count, less the time since it came).</summary>
        public float SecondsLeft(float now) => System.Math.Max(0f, State.SecondsLeft - (now - _stateAt));

        // ------------------------------------------------------------ rooms and seats

        public void CreateRoom(int cannons, int bestOf, bool teams, int skill) =>
            Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = cannons, BestOf = bestOf, Teams = teams, Skill = (byte)skill }));
        public void UpdateRoom(int cannons, int bestOf, bool teams, int skill)
        {
            if (Room == null) return;
            RoomConfig c = Room.Config.Clone();
            c.Mode = GameMode.Salvo; c.Robots = cannons; c.BestOf = bestOf; c.Teams = teams; c.Skill = (byte)skill;
            Send(Codec.UpdateConfig(c));
        }
        public void Join(string roomId) => Send(Codec.Watch(roomId));
        public void LeaveRoom()
        {
            Send(Codec.Leave());
            Room = null;
            Reset();
            Send(Codec.ListRooms());
        }
        public void TakeSeat(int seat) => Send(Codec.TakeSeat(seat));
        public void LeaveSeat() => Send(Codec.LeaveSeat());
        public void PickGunner(string key) => Send(Codec.PickBot(key ?? ""));
        public void Start() => Send(Codec.StartMatch());
        public int MySeat => Room == null || MyUserId == null ? -1 : System.Array.FindIndex(Room.Seats, s => s.UserId == MyUserId);
        public bool IsHost => Room != null && MyUserId != null && Room.HostUserId == MyUserId;

        // ------------------------------------------------------------ in play

        public override void Say(string words, float now)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) return;
            LogMyWords(words);
            Send(Codec.Order(words));
        }

        public override void PickItem(SalvoItem item) => Send(SalvoCodec.PickItem(item));
        public override void Buy(SalvoItem item) => Send(SalvoCodec.Buy(item));
        public override void SetReady(bool ready) => Send(Codec.SetReady(ready));
        public override void Hold(bool on) => Send(SalvoCodec.Hold(on));
        public override void Skip() => Send(SalvoCodec.Skip());
    }
}
