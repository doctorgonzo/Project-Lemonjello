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
    /// One client. A receive loop reads and handles its messages; a single send loop writes queued messages, so sends
    /// never overlap. A client that falls too far behind is dropped rather than letting its queue grow without limit.
    /// </summary>
    public sealed class Connection
    {
        private const int MaxQueued = 600; // about 30 s of frames at 20 per second

        private static int _nextId;
        private readonly WebSocket _ws;
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private readonly Channel<byte[]> _out = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        private int _queued;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public int Id { get; } = Interlocked.Increment(ref _nextId);
        public string Name { get; private set; } = "";
        public Room Room { get; internal set; }

        public Connection(WebSocket ws, Lobby lobby, ILogger log) { _ws = ws; _lobby = lobby; _log = log; }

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
                Send(Codec.Welcome(Id));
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
            }
        }

        private async Task Refuse(string why)
        {
            Send(Codec.Error(why));
            await Task.Delay(100); // let the error go out before closing
        }

        private void Handle(byte[] msg, int length)
        {
            using BinaryReader body = Codec.Body(msg, length);
            switch ((MsgType)msg[0])
            {
                case MsgType.Hello:
                    Name = Codec.ReadString(body, 32) ?? "";
                    break;
                case MsgType.ListRooms:
                    Send(Codec.RoomList(_lobby.List()));
                    break;
                case MsgType.CreateRoom:
                {
                    MatchSettings s = Codec.ReadSettings(body);
                    string bad = MatchSetup.Validate(s);
                    if (bad != null) { Send(Codec.Error(bad)); break; }
                    _lobby.Create(this, s);
                    break;
                }
                case MsgType.Watch:
                {
                    string id = Codec.ReadString(body, 16) ?? "";
                    if (!_lobby.Watch(this, id)) Send(Codec.Error($"no room '{id}'"));
                    break;
                }
                case MsgType.StartMatch:
                    if (Room == null) Send(Codec.Error("not in a room"));
                    else if (!Room.Start()) Send(Codec.Error("the match already started"));
                    break;
                case MsgType.Leave:
                    _lobby.Leave(this);
                    break;
                default:
                    Send(Codec.Error("unknown message"));
                    break;
            }
        }
    }
}
