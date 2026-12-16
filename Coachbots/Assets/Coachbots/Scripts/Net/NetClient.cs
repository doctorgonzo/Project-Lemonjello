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
        public NetClient(string url, string token)
        {
            _ = Run(new Uri(url), token);
        }

        public void Send(byte[] message)
        {
            if (!_closed) _out.Add(message);
        }

        public bool TryReceive(out byte[] message) => _in.TryDequeue(out message);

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
