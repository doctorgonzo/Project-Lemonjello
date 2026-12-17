using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace Coachbots.Net
{
    /// <summary>
    /// A WebSocket connection to the game server, safe to drive from a game loop: connecting, reading and writing happen
    /// on background tasks, and the game takes whole messages off <see cref="TryReceive"/> once per frame.
    /// </summary>
    public sealed class NetClient : IDisposable
    {
        private readonly ClientWebSocket _ws = new ClientWebSocket();
        private readonly ConcurrentQueue<byte[]> _in = new ConcurrentQueue<byte[]>();
        private readonly BlockingCollection<byte[]> _out = new BlockingCollection<byte[]>();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private volatile string _failure;
        private volatile bool _connected, _closed;

        /// <summary>Connected and not yet closed.</summary>
        public bool Connected => _connected && !_closed;
        /// <summary>The connection has ended (closed, refused or failed). See <see cref="Failure"/>.</summary>
        public bool Closed => _closed;
        /// <summary>Why the connection failed, or null.</summary>
        public string Failure => _failure;

        /// <param name="token">Session token from signing in, or null to only list and watch rooms.</param>
        /// <param name="url">The server's address in any form <see cref="TryHttpBase"/> takes: https://host, ws://host:port/ws, a bare domain...</param>
        public NetClient(string url, string token)
        {
            _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20); // a tunnel or proxy in between drops quiet connections
            _ = Run(new Uri(WsUrl(url)), token);
        }

        // ------------------------------------------------------------------ server addresses

        /// <summary>
        /// The one place a server address is tidied up. Takes what a person might type or paste (https://play.example.com/,
        /// play.example.com, localhost:5280, ws://127.0.0.1:5280/ws) and gives the server's web address without a path or
        /// trailing slash: https://play.example.com, http://localhost:5280. With no scheme it assumes https, or http for
        /// this machine and plain IP addresses. False when it isn't an address.
        /// </summary>
        public static bool TryHttpBase(string address, out string httpBase)
        {
            httpBase = null;
            string a = (address ?? "").Trim();
            if (a.Length == 0 || a.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '@', '?', '#' }) >= 0) return false;
            string scheme, rest;
            int sep = a.IndexOf("://", StringComparison.Ordinal);
            if (sep >= 0)
            {
                string given = a.Substring(0, sep).ToLowerInvariant();
                if (given == "https" || given == "wss") scheme = "https";
                else if (given == "http" || given == "ws") scheme = "http";
                else return false;
                rest = a.Substring(sep + 3);
            }
            else { scheme = null; rest = a; }
            int slash = rest.IndexOf('/');
            if (slash >= 0) rest = rest.Substring(0, slash);
            if (rest.Length == 0) return false;
            if (!Uri.TryCreate("http://" + rest, UriKind.Absolute, out Uri u) || string.IsNullOrEmpty(u.Host)) return false;
            if (u.HostNameType != UriHostNameType.Dns && u.HostNameType != UriHostNameType.IPv4 && u.HostNameType != UriHostNameType.IPv6) return false;
            string host = u.Host.ToLowerInvariant();
            if (u.HostNameType == UriHostNameType.IPv6 && !host.StartsWith("[", StringComparison.Ordinal)) host = "[" + host + "]";
            if (scheme == null) scheme = host == "localhost" || u.HostNameType != UriHostNameType.Dns ? "http" : "https";
            // A port is kept only when one was written and it isn't the scheme's own.
            bool portWritten = rest.LastIndexOf(':') > rest.LastIndexOf(']');
            bool keepPort = portWritten && u.Port != (scheme == "https" ? 443 : 80);
            httpBase = scheme + "://" + host + (keepPort ? ":" + u.Port : "");
            return true;
        }

        /// <summary>As <see cref="TryHttpBase"/>; throws <see cref="UriFormatException"/> when it isn't an address.</summary>
        public static string HttpBase(string address) =>
            TryHttpBase(address, out string b) ? b : throw new UriFormatException("Not a server address: " + address);

        /// <summary>The WebSocket address of a server: https://host becomes wss://host/ws, http://host:port becomes ws://host:port/ws.</summary>
        public static string WsUrl(string address) => "ws" + HttpBase(address).Substring(4) + "/ws";

        public void Send(byte[] message)
        {
            if (!_closed) _out.Add(message);
        }

        public bool TryReceive(out byte[] message)
        {
            if (!_in.TryDequeue(out message)) return false;
            if (message.Length > 0 && message[0] == (byte)MsgType.Welcome) UseServerSettings(message);
            return true;
        }

        /// <summary>
        /// While connected, the game's settings are the server's (sent at Welcome), so what a player sees matches what the
        /// server runs, and SALVO's replays stay in step. <see cref="Dispose"/> goes back to this machine's own.
        /// </summary>
        private static void UseServerSettings(byte[] message)
        {
            try
            {
                using var r = new BinaryReader(new MemoryStream(message, 1, message.Length - 1));
                Codec.WelcomeInfo w = Codec.ReadWelcome(r);
                if (w.Protocol != Codec.ProtocolVersion) return;
                Settings.GameSettings.Arena.UseRemote(w.ArenaSettings, typeof(Sim.ArenaConfig));
                Settings.GameSettings.Salvo.UseRemote(w.SalvoSettings, typeof(Salvo.SalvoConfig));
                Settings.GameSettings.Punch.UseRemote(w.PunchSettings, typeof(Punch.PunchConfig));
            }
            catch (Exception) { // an unreadable Welcome is reported by the game itself
            }
        }

        /// <summary>Presses an order button for your own robot (mid-match). Refusals come back as OrderReply; success as OrdersState.</summary>
        public void SendPressButton(Sim.OrderButton b) => Send(Codec.PressButton(b));
        /// <summary>Fires your robot's ability (mid-match). It shows in frames (AbilityUsed event); a refusal comes back as Error.</summary>
        public void SendUseAbility() => Send(Codec.UseAbility());
        /// <summary>Picks your seat's ability (room waiting or series break). It shows in your RoomState seat only.</summary>
        public void SendPickAbility(Api.AbilityType a) => Send(Codec.PickAbility(a));

        private async Task Run(Uri url, string token)
        {
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _cts.Token))
                    await _ws.ConnectAsync(url, linked.Token).ConfigureAwait(false);
                _connected = true;
                _out.Add(Codec.Hello(token));
                Task writer = Task.Run(WriteLoop);
                await ReadLoop().ConfigureAwait(false);
                _cts.Cancel();
                try { await writer.ConfigureAwait(false); } catch { }
            }
            catch (OperationCanceledException) when (!_connected) { _failure = $"no answer from {url.Host}:{url.Port}"; }
            catch (OperationCanceledException) { }
            catch (WebSocketException e) { _failure = _connected ? "connection lost" : $"can't reach the server ({e.Message})"; }
            catch (Exception e) { _failure = e.Message; }
            finally { _closed = true; }
        }

        private async Task ReadLoop()
        {
            var buf = new byte[1 << 16];
            while (_ws.State == WebSocketState.Open)
            {
                using (var ms = new MemoryStream())
                {
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), _cts.Token).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) return;
                        ms.Write(buf, 0, r.Count);
                    } while (!r.EndOfMessage);
                    if (ms.Length > 0) _in.Enqueue(ms.ToArray());
                }
            }
        }

        private async Task WriteLoop()
        {
            try
            {
                foreach (byte[] msg in _out.GetConsumingEnumerable(_cts.Token))
                    await _ws.SendAsync(new ArraySegment<byte>(msg), WebSocketMessageType.Binary, true, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { _cts.Cancel(); }
        }

        public void Dispose()
        {
            if (_ws.State == WebSocketState.Open)
            {
                try { _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(500); } catch { }
            }
            _closed = true;
            _cts.Cancel();
            _out.CompleteAdding();
            Settings.GameSettings.Arena.ClearRemote();
            Settings.GameSettings.Salvo.ClearRemote();
        }
    }

    /// <summary>
    /// Paces playback of a server match: shows it about 100 ms behind the newest frame, so the 20-a-second frames play
    /// smoothly at 60 ticks a second, and catches up if it falls too far behind (a stall, a hitch).
    /// </summary>
    public sealed class PlaybackClock
    {
        public const int TargetDelayTicks = 6;   // 100 ms
        public const int CatchUpTicks = 30;      // more than half a second behind: skip forward
        private float _accumulator;
        private bool _started;

        /// <summary>How many ticks to advance this frame, given real seconds passed and the mirror's buffer.</summary>
        public int TicksToAdvance(float realSeconds, float dt, int buffered, bool endReceived)
        {
            if (!_started)
            {
                if (buffered < TargetDelayTicks && !endReceived) return 0;
                _started = true;
            }
            if (buffered > CatchUpTicks) { _accumulator = 0f; return buffered - TargetDelayTicks; }
            _accumulator += realSeconds;
            // Run a touch fast or slow to drift back towards the target delay.
            float rate = buffered > TargetDelayTicks + 3 ? 1.1f : buffered < TargetDelayTicks - 3 && !endReceived ? 0.9f : 1f;
            int n = (int)(_accumulator * rate / dt);
            _accumulator -= n * dt / rate;
            if (n > buffered) { n = buffered; _accumulator = 0f; }
            return n;
        }
    }
}
