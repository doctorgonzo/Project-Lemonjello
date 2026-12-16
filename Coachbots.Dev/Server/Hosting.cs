using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// Who is really asking, when the server sits behind a Cloudflare tunnel (multiplayer phase 8). cloudflared runs on the
    /// same machine and connects from localhost, putting the player's address in CF-Connecting-IP. That header is believed
    /// only when the direct peer is this machine; anyone else could have typed it.
    /// </summary>
    public static class HostInfo
    {
        /// <summary>Headers a proxy adds. A request carrying any of them did not start on this machine.</summary>
        private static readonly string[] ForwardHeaders = { "CF-Connecting-IP", "X-Forwarded-For", "X-Real-IP", "Forwarded", "CF-Ray" };

        private static bool IsLoopback(IPAddress ip) => ip != null && (IPAddress.IsLoopback(ip) || (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4())));

        /// <summary>The player's address for logs and per-address limits.</summary>
        public static string ClientIp(HttpContext ctx)
        {
            IPAddress peer = ctx.Connection.RemoteIpAddress;
            if (IsLoopback(peer))
            {
                string cf = ctx.Request.Headers["CF-Connecting-IP"].ToString().Trim();
                if (cf.Length > 0 && cf.Length <= 45 && IPAddress.TryParse(cf, out IPAddress real)) return real.ToString();
            }
            if (peer == null) return "unknown";
            return (peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer).ToString();
        }

        /// <summary>True only for a request made on this machine itself, not one a tunnel or proxy passed on.</summary>
        public static bool IsLocalOperator(HttpContext ctx)
        {
            if (!IsLoopback(ctx.Connection.RemoteIpAddress)) return false;
            foreach (string h in ForwardHeaders) if (ctx.Request.Headers.ContainsKey(h)) return false;
            return true;
        }

        /// <summary>Players' words in logs: the first 80 characters, on one line (my call).</summary>
        public static string Clip(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text ?? "")
            {
                if (sb.Length >= 80) { sb.Append("..."); break; }
                sb.Append(char.IsControl(c) ? ' ' : c);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// How many clients may be connected at once, in total and from one address (my calls: 200 and 8), and who is
    /// connected now. A connection over a limit is accepted just long enough to be told why, then closed.
    /// </summary>
    public sealed class ConnectionGate
    {
        public const string Full = "the server is full right now, try again in a few minutes";
        public const string TooManyFromHere = "too many connections from your network: close another Coachbots window, or try again in a minute";

        private readonly object _lock = new object();
        private readonly Dictionary<string, int> _perIp = new Dictionary<string, int>();
        private readonly ConcurrentDictionary<Connection, byte> _live = new ConcurrentDictionary<Connection, byte>();
        private int _count;

        public int MaxTotal { get; }
        public int MaxPerIp { get; }
        public int Refused { get; private set; }

        public ConnectionGate(int maxTotal, int maxPerIp) { MaxTotal = maxTotal; MaxPerIp = maxPerIp; }

        public int Count { get { lock (_lock) return _count; } }
        public int Addresses { get { lock (_lock) return _perIp.Count; } }

        /// <summary>Takes a place for a new connection. Returns null, or the reason there is none (then nothing was taken).</summary>
        public string TryEnter(string ip)
        {
            lock (_lock)
            {
                _perIp.TryGetValue(ip, out int here);
                if (_count >= MaxTotal) { Refused++; return Full; }
                if (here >= MaxPerIp) { Refused++; return TooManyFromHere; }
                _count++;
                _perIp[ip] = here + 1;
                return null;
            }
        }

        public void Leave(string ip)
        {
            lock (_lock)
            {
                _count = Math.Max(0, _count - 1);
                if (_perIp.TryGetValue(ip, out int here))
                {
                    if (here <= 1) _perIp.Remove(ip); else _perIp[ip] = here - 1;
                }
            }
        }

        public void Add(Connection c) => _live[c] = 0;
        public void Remove(Connection c) => _live.TryRemove(c, out _);

        /// <summary>Different signed-in accounts connected right now.</summary>
        public int SignedInUsers => _live.Keys.Select(c => c.User?.Id).Where(id => id != null).Distinct().Count();
    }

    /// <summary>
    /// Appends every log line to a file per day under the data folder (logs/server-YYYYMMDD.log, local date), besides the
    /// console. Callers never log session tokens, keys or secrets, and clip players' words (HostInfo.Clip).
    /// </summary>
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        private readonly object _lock = new object();
        private readonly string _dir;
        private StreamWriter _writer;
        private string _date = "";

        public FileLoggerProvider(string dir) { _dir = dir; Directory.CreateDirectory(dir); }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        private void Write(string category, LogLevel level, string message, Exception error)
        {
            DateTime now = DateTime.Now;
            string date = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            string line = $"{now:yyyy-MM-dd HH:mm:ss.fff} {Short(level)} {category}: {message.Replace("\r", " ").Replace("\n", " ")}";
            if (error != null) line += $" | {error.GetType().Name}: {error.Message.Replace("\r", " ").Replace("\n", " ")}";
            lock (_lock)
            {
                try
                {
                    if (_writer == null || date != _date)
                    {
                        _writer?.Dispose();
                        var stream = new FileStream(Path.Combine(_dir, $"server-{date}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                        _date = date;
                    }
                    _writer.WriteLine(line);
                }
                catch (IOException) { } // a full disk or a locked file must not take the server down
                catch (UnauthorizedAccessException) { }
            }
        }

        private static string Short(LogLevel level) => level switch
        {
            LogLevel.Trace => "TRCE", LogLevel.Debug => "DBUG", LogLevel.Information => "INFO", LogLevel.Warning => "WARN",
            LogLevel.Error => "FAIL", LogLevel.Critical => "CRIT", _ => "NONE",
        };

        public void Dispose()
        {
            lock (_lock) { _writer?.Dispose(); _writer = null; }
        }

        private sealed class FileLogger : ILogger
        {
            private readonly FileLoggerProvider _owner;
            private readonly string _category;
            public FileLogger(FileLoggerProvider owner, string category) { _owner = owner; _category = category; }
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel level) => level != LogLevel.None;
            public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                if (!IsEnabled(level)) return;
                _owner.Write(_category, level, formatter(state, exception) ?? "", exception);
            }
        }
    }
}
