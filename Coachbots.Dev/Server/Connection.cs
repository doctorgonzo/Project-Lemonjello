using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Coachbots.Net;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// One client. Its first message must be Hello (with a session token, or none to only list and watch). A receive loop
    /// handles its messages; a single send loop writes queued messages so sends never overlap. A client that falls too far
    /// behind is dropped rather than letting its queue grow without limit.
    /// </summary>
    public sealed class Connection
    {
        private const int MaxQueued = 600; // about 30 s of frames at 20 per second

        private static int _nextId;
        private readonly WebSocket _ws;
        private readonly Lobby _lobby;
        private readonly Auth _auth;
        private readonly ILogger _log;
        private readonly Channel<byte[]> _out = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        private int _queued;
        private bool _greeted;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public int Id { get; } = Interlocked.Increment(ref _nextId);
        /// <summary>The signed-in account, or null for a watcher who hasn't signed in.</summary>
        public User User { get; private set; }
        public IGameRoom Room { get; internal set; }
        /// <summary>Punch!: this player lets watchers hear their voice (off until their game says, from its opt-out setting).</summary>
        public bool ShareVoice { get; private set; }

        /// <summary>The player's address (the real one when behind the tunnel; see HostInfo.ClientIp).</summary>
        public string Ip { get; }

        public Connection(WebSocket ws, Lobby lobby, Auth auth, ILogger log, string ip = "") { _ws = ws; _lobby = lobby; _auth = auth; _log = log; Ip = ip; }

        /// <summary>For a connection over a limit: says why in words the game shows, then closes.</summary>
        public static async Task TurnAway(WebSocket ws, string why)
        {
            try
            {
                await ws.SendAsync(Codec.Error(why), WebSocketMessageType.Binary, true, CancellationToken.None);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, why.Length > 120 ? why.Substring(0, 120) : why, cts.Token);
            }
            catch (WebSocketException) { }
            catch (OperationCanceledException) { }
        }

        public void Send(byte[] message)
        {
            if (Interlocked.Increment(ref _queued) > MaxQueued)
            {
                _log.LogWarning("Client {Id} fell behind; dropping it", Id);
                _cts.Cancel();
                return;
            }
            _out.Writer.TryWrite(message);
        }

        public async Task RunAsync(CancellationToken aborted)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, _cts.Token);
            Task sender = SendLoop(linked.Token);
            try
            {
                using var helloTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using (helloTimeout.Token.Register(() => { if (!_greeted) _cts.Cancel(); }))
                    await ReceiveLoop(linked.Token);
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
            finally
            {
                _lobby.Leave(this);
                _out.Writer.TryComplete();
                _cts.Cancel();
                try { await sender; } catch { }
                if (_ws.State == WebSocketState.Open)
                    try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { }
            }
        }

        private async Task SendLoop(CancellationToken ct)
        {
            try
            {
                while (await _out.Reader.WaitToReadAsync(ct))
                    while (_out.Reader.TryRead(out byte[] msg))
                    {
                        Interlocked.Decrement(ref _queued);
                        await _ws.SendAsync(msg, WebSocketMessageType.Binary, true, ct);
                    }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { _cts.Cancel(); }
        }

        private async Task ReceiveLoop(CancellationToken ct)
        {
            var buffer = new byte[Codec.MaxClientMessage];
            while (_ws.State == WebSocketState.Open)
            {
                int length = 0;
                WebSocketReceiveResult r;
                do
                {
                    if (length >= buffer.Length) { await Refuse("message too large"); return; }
                    r = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), ct);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    length += r.Count;
                } while (!r.EndOfMessage);
                if (r.MessageType != WebSocketMessageType.Binary || length == 0) { await Refuse("binary messages only"); return; }

                try { Handle(buffer, length); }
                catch (Exception e) when (e is EndOfStreamException || e is InvalidDataException || e is ArgumentException)
                {
                    await Refuse("malformed message");
                    return;
                }
                if (!_greeted) { await Refuse("say hello first"); return; }
            }
        }

        private async Task Refuse(string why)
        {
            Send(Codec.Error(why));
            await Task.Delay(100); // let the error go out before closing
        }

        private void Reply(string error)
        {
            if (error != null) Send(Codec.Error(error));
        }

        private void Handle(byte[] msg, int length)
        {
            using BinaryReader body = Codec.Body(msg, length);
            var type = (MsgType)msg[0];
            if (!_greeted)
            {
                if (type != MsgType.Hello) return; // ReceiveLoop refuses
                User = _auth.UserForToken(Codec.ReadString(body, 128));
                _greeted = true;
                // The session token is never logged, only who it belongs to.
                if (User != null) _log.LogInformation("Client {Id} from {Ip}: signed in as {User} ({UserId})", Id, Ip, User.Name, User.Id);
                else _log.LogInformation("Client {Id} from {Ip}: not signed in (watching only)", Id, Ip);
                Send(Codec.Welcome(Id, User != null, User?.Id, User?.Name, ServerSettings.ArenaText, ServerSettings.SalvoText, ServerSettings.PunchText));
                return;
            }
            switch (type)
            {
                case MsgType.ListRooms: Send(Codec.RoomList(_lobby.List())); break;
                case MsgType.CreateRoom: Reply(_lobby.Create(this, Codec.ReadConfig(body))); break;
                case MsgType.Watch:
                {
                    string id = Codec.ReadString(body, 16) ?? "";
                    Reply(_lobby.Watch(this, id));
                    break;
                }
                case MsgType.Leave: _lobby.Leave(this); break;
                case MsgType.StartMatch: Reply(Room == null ? "not in a room" : Room.Start(this)); break;
                case MsgType.TakeSeat: { int seat = body.ReadInt32(); Reply(Room == null ? "not in a room" : Room.TakeSeat(this, seat)); break; }
                case MsgType.LeaveSeat: Reply(Room == null ? "not in a room" : Room.LeaveSeat(this)); break;
                case MsgType.PickBot: { string bot = Codec.ReadString(body, 64); Reply(Room == null ? "not in a room" : Room.PickBot(this, bot)); break; }
                case MsgType.SetReady: { bool ready = body.ReadBoolean(); Reply(Room == null ? "not in a room" : Room.SetReady(this, ready)); break; }
                case MsgType.UpdateConfig:
                {
                    RoomConfig c = Codec.ReadConfig(body);
                    string bad = MatchSetup.Validate(c, _lobby.TestMode);
                    Reply(bad ?? (Room == null ? "not in a room" : Room.UpdateConfig(this, c)));
                    break;
                }
                case MsgType.Order:
                {
                    string words = Codec.ReadString(body, 1024);
                    Reply(Room == null ? "not in a room" : Room.Order(this, words));
                    break;
                }
                case MsgType.SlowMo: { bool on = body.ReadBoolean(); Room?.SlowMo(this, on); break; }
                case MsgType.PressButton: { var b = (Sim.OrderButton)body.ReadByte(); Reply(Room == null ? "not in a room" : Room.PressButton(this, b)); break; }
                case MsgType.UseAbility: Reply(Room == null ? "not in a room" : Room.UseAbility(this)); break;
                case MsgType.PickAbility: { var a = (Api.AbilityType)body.ReadByte(); Reply(Room == null ? "not in a room" : Room.PickAbility(this, a)); break; }
                case MsgType.SalvoPickItem: { var it = (Api.SalvoItem)body.ReadByte(); Reply(Room == null ? "not in a room" : Room.SalvoPickItem(this, it)); break; }
                case MsgType.SalvoBuy: { var it = (Api.SalvoItem)body.ReadByte(); Reply(Room == null ? "not in a room" : Room.SalvoBuy(this, it)); break; }
                case MsgType.SalvoHold: { bool on = body.ReadBoolean(); Room?.SalvoHold(this, on); break; }
                case MsgType.SalvoResync: Room?.SalvoResync(this); break;
                case MsgType.SalvoSkip: Reply(Room == null ? "not in a room" : Room.SalvoSkip(this)); break;
                case MsgType.ListBots:
                    if (User == null) Send(Codec.Error("sign in to see your bots"));
                    else Send(Codec.BotList(_lobby.Library.List(User.Id)));
                    break;
                case MsgType.UploadBot:
                {
                    UploadBotInfo info = Codec.ReadUploadBot(body);
                    User user = User;
                    // Compiling takes a moment: off the receive loop.
                    _ = Task.Run(() =>
                    {
                        UploadReplyInfo reply;
                        try { reply = _lobby.Upload(user, info); }
                        catch (Exception e)
                        {
                            _log.LogError(e, "Upload failed for client {Id}", Id);
                            reply = new UploadReplyInfo { LocalId = info.LocalId ?? "", Error = "the upload failed on the server" };
                        }
                        Send(Codec.UploadReply(reply));
                        if (reply.Ok) Send(Codec.BotList(_lobby.Library.List(user.Id)));
                    });
                    break;
                }
                case MsgType.CoachNote:
                {
                    string note = Codec.ReadString(body, OnlineCoaching.MaxNoteChars * 2);
                    Reply(Room == null ? "not in a room" : Room.CoachNote(this, note));
                    break;
                }
                case MsgType.CancelCoach: Reply(Room == null ? "not in a room" : Room.CancelCoach(this)); break;
                case MsgType.VoteRematch: { bool yes = body.ReadBoolean(); Reply(Room == null ? "not in a room" : Room.VoteRematch(this, yes)); break; }
                case MsgType.GetBotCode: { string id = Codec.ReadString(body, 128); Send(Codec.BotCode(_lobby.BotCode(User, id))); break; }
                // Punch! phase 11 (protocol 12): betting and listen-in.
                case MsgType.PunchBet:
                {
                    (Punch.BetMarket market, int option, long stake) = PunchBetCodec.ReadBet(body);
                    Reply(Room is PunchRoom pr ? pr.Bet(this, market, option, stake) : "bets are on Punch! fights");
                    break;
                }
                case MsgType.PunchFlashAnswer:
                {
                    (int round, int option) = PunchBetCodec.ReadFlashAnswer(body);
                    Reply(Room is PunchRoom pr ? pr.AnswerFlash(this, round, option) : "bets are on Punch! fights");
                    break;
                }
                case MsgType.PunchListen: { bool on = body.ReadBoolean(); Reply(Room is PunchRoom pr ? pr.Listen(this, on) : "listening in is for Punch! fights"); break; }
                case MsgType.PunchVoiceShare: ShareVoice = body.ReadBoolean(); break;
                case MsgType.PunchVoice:
                {
                    // Never logged and never stored: relayed (or dropped) at once.
                    PunchVoiceChunk chunk = PunchVoiceCodec.ReadVoice(body);
                    (Room as PunchRoom)?.Voice(this, chunk);
                    break;
                }
                case MsgType.Hello: Send(Codec.Error("already said hello")); break;
                default: Send(Codec.Error("unknown message")); break;
            }
        }
    }
}
