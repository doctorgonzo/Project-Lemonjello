using System;
using System.Collections.Generic;
using Coachbots.Net;
using Coachbots.Punch;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch! on the game server (phase 8): the room list (Punch! rooms only), a room's two corners, and the fight as
    /// the server plays it, kept in a PunchMirror. Everything the server says arrives through Update; requests go out at
    /// once. Corner lines (both corners' words, answers and barks) queue up for the viewer to show and speak.
    /// </summary>
    public sealed class PunchOnline : IDisposable
    {
        private NetClient _net;
        private readonly string _server, _token;
        private float _nextList, _clockAt;

        public bool Welcomed { get; private set; }
        public bool SignedIn { get; private set; }
        public string MyUserId { get; private set; }
        public List<RoomInfo> Rooms { get; private set; } = new List<RoomInfo>();
        /// <summary>The room we're in, or null in the room list.</summary>
        public RoomStateInfo Room { get; private set; }
        /// <summary>The fight being played (or last played) in the room, or null.</summary>
        public PunchMirror Mirror { get; private set; }
        /// <summary>Counts fights started in this room, so the viewer knows a new one began.</summary>
        public int FightNumber { get; private set; }
        public readonly Queue<PunchCornerInfo> Corner = new Queue<PunchCornerInfo>();
        public string Note { get; private set; }
        public float NoteAt { get; private set; }
        public string Failure => _net == null ? "not connected" : _net.Closed ? (_net.Failure ?? "disconnected") : null;

        // ------------------------------------------------------------ phase 11: betting and listen-in

        /// <summary>The betting desk for the room's fight (watchers only; the UI talks to it as IPunchBetDesk).</summary>
        public PunchOnlineDesk Desk { get; }
        /// <summary>Coaches' voice chunks for a watcher listening in, oldest first (the viewer plays them).</summary>
        public readonly Queue<PunchVoiceChunk> VoiceIn = new Queue<PunchVoiceChunk>();
        /// <summary>Watchers listening in on the room (coaches see "N LISTENING").</summary>
        public int Listeners { get; private set; }
        /// <summary>This watcher wants to hear the corners (sent on joining each room, and when it changes).</summary>
        public bool Listening { get; private set; }
        /// <summary>The opt-out setting: may watchers hear this player's voice? Told to the server once it's welcomed us.</summary>
        public bool ShareVoice { get; private set; }
        private string _listenSentFor;

        public void SetShareVoice(bool on)
        {
            ShareVoice = on;
            if (Welcomed) Send(PunchBetCodec.VoiceShare(on));
        }

        public void SetListening(bool on)
        {
            Listening = on;
            if (!on) VoiceIn.Clear();
            if (Room != null && MySeat < 0) { Send(PunchBetCodec.Listen(on)); _listenSentFor = Room.Id; }
        }

        /// <summary>A coach's voice chunk, while the talk button is held (only when sharing).</summary>
        public void SendVoice(PunchVoiceChunk c) { if (ShareVoice) Send(PunchVoiceCodec.Voice(c)); }

        public PunchOnline(string serverBase, string token, bool shareVoice = true)
        {
            _server = serverBase; _token = token;
            ShareVoice = shareVoice;
            Desk = new PunchOnlineDesk(Send);
            _net = new NetClient(serverBase, token);
        }

        public void Dispose()
        {
            if (_net != null && _net.Connected) _net.Send(Codec.Leave());
            _net?.Dispose();
            _net = null;
        }

        private void Send(byte[] msg) { if (_net != null && _net.Connected) _net.Send(msg); }

        public void Update(float now)
        {
            while (_net != null && _net.TryReceive(out byte[] msg))
            {
                var body = Codec.Body(msg);
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.Welcome:
                    {
                        Codec.WelcomeInfo w = Codec.ReadWelcome(body);
                        Welcomed = true; SignedIn = w.SignedIn; MyUserId = w.SignedIn ? w.UserId : null;
                        if (w.Protocol != Codec.ProtocolVersion) SetNote($"the server speaks protocol {w.Protocol}, this game {Codec.ProtocolVersion}: update one of them", now);
                        Desk.SignedIn = w.SignedIn;
                        Send(PunchBetCodec.VoiceShare(ShareVoice));
                        Send(Codec.ListRooms());
                        _nextList = now + 4f;
                        break;
                    }
                    case MsgType.RoomList: Rooms = Codec.ReadRoomList(body).FindAll(r => r.Mode == GameMode.Punch); break;
                    case MsgType.RoomState:
                        Room = Codec.ReadRoomState(body);
                        Desk.Coach = MySeat >= 0;
                        // A new room: say again whether we're listening in (the server forgets on leaving).
                        if (Listening && MySeat < 0 && _listenSentFor != Room.Id) { Send(PunchBetCodec.Listen(true)); _listenSentFor = Room.Id; }
                        break;
                    case MsgType.PunchStart:
                        Mirror = new PunchMirror(PunchCodec.ReadStart(body));
                        FightNumber++;
                        Corner.Clear();
                        Desk.Reset();
                        Desk.Mirror = Mirror;
                        VoiceIn.Clear();
                        break;
                    case MsgType.PunchBoard:
                    case MsgType.PunchFlash:
                    case MsgType.PunchBook:
                        Desk.Take(Codec.TypeOf(msg), body);
                        break;
                    case MsgType.PunchVoiceOut:
                    {
                        PunchVoiceChunk v = PunchVoiceCodec.ReadVoiceOut(body);
                        if (Listening && MySeat < 0) { VoiceIn.Enqueue(v); while (VoiceIn.Count > 60) VoiceIn.Dequeue(); }
                        break;
                    }
                    case MsgType.PunchListeners: Listeners = body.ReadInt32(); break;
                    case MsgType.PunchOrders: Mirror?.Add(PunchCodec.ReadOrders(body)); break;
                    case MsgType.PunchClock: Mirror?.SetClock(PunchCodec.ReadClock(body)); _clockAt = now; break;
                    case MsgType.PunchCorner: Corner.Enqueue(PunchCodec.ReadCorner(body)); break;
                    case MsgType.Error: SetNote(Codec.ReadString(body) ?? "", now); break;
                }
            }
            if (Welcomed && Room == null && now > _nextList) { Send(Codec.ListRooms()); _nextList = now + 4f; }
        }

        private void SetNote(string text, float now) { Note = text; NoteAt = now; }

        /// <summary>Seconds left before the bell now (the clock's count, less the time since it came).</summary>
        public float BellIn(float now) => Mirror == null ? 0f : Math.Max(0f, Mirror.Clock.SecondsLeft - (now - _clockAt) * Math.Max(1f, Room?.Config.Speed ?? 1f));

        // ------------------------------------------------------------ rooms and corners

        public void CreateRoom(bool title) => Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 2, Title = title }));
        public void SetTitle(bool title)
        {
            if (Room == null) return;
            RoomConfig c = Room.Config.Clone();
            c.Mode = GameMode.Punch; c.Robots = 2; c.Title = title;
            Send(Codec.UpdateConfig(c));
        }
        public void Join(string roomId) => Send(Codec.Watch(roomId));
        public void LeaveRoom()
        {
            Send(Codec.Leave());
            Room = null; Mirror = null;
            Corner.Clear();
            VoiceIn.Clear();
            Desk.Reset(); Desk.Mirror = null; Desk.Coach = false;
            _listenSentFor = null; Listeners = 0;
            Send(Codec.ListRooms());
        }
        public void TakeSeat(int seat) => Send(Codec.TakeSeat(seat));
        public void LeaveSeat() => Send(Codec.LeaveSeat());
        public void SetReady(bool ready) => Send(Codec.SetReady(ready));
        public void Start() => Send(Codec.StartMatch());
        public void Say(string words) { if (!string.IsNullOrWhiteSpace(words)) Send(Codec.Order(words.Trim())); }

        public int MySeat => Room == null || MyUserId == null ? -1 : Array.FindIndex(Room.Seats, s => s.UserId == MyUserId);
        public bool IsHost => Room != null && MyUserId != null && Room.HostUserId == MyUserId;
        public bool Fighting => Room != null && Room.State == 1;
        public bool MeReady => MySeat >= 0 && Room.Seats[MySeat].Ready;
    }
}
