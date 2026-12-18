using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Coachbots.Punch;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// Punch! play-money wallets, one per signed-in account (phase 11), saved as DATA/punch-wallets.json keyed by account
    /// id (PunchWallet.Save text). Online bets settle here, so nobody can edit their chips locally. Changes save at once
    /// (a temp file, then a move). Without a data folder (tests that build a lobby in memory) they live in memory only.
    /// </summary>
    public sealed class PunchWallets
    {
        private readonly object _lock = new object();
        private readonly string _file;
        private readonly ILogger _log;
        private readonly Func<DateTime> _now;
        private readonly Dictionary<string, string> _saved;
        private readonly Dictionary<string, PunchWallet> _live = new Dictionary<string, PunchWallet>();

        public PunchWallets(string dataDir, ILogger log, Func<DateTime> now = null)
        {
            _log = log; _now = now ?? (() => DateTime.Now); // the server machine's local day, like the spending cap's
            _file = dataDir == null ? null : Path.Combine(dataDir, "punch-wallets.json");
            _saved = new Dictionary<string, string>();
            if (_file != null && File.Exists(_file))
            {
                try { _saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file)) ?? _saved; }
                catch (Exception e) { _log?.LogError(e, "Couldn't read the Punch! wallets; starting from what could be read"); }
            }
        }

        /// <summary>The server's day (yyyy-MM-dd), for the daily top-up.</summary>
        public string Today => _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>
        /// Runs <paramref name="use"/> on the account's wallet (topped up first if broke and it's a new day), then saves
        /// it. Holds the store's lock: callers may hold a room's lock (always room first, then this).
        /// </summary>
        public T With<T>(string userId, Func<PunchWallet, T> use)
        {
            lock (_lock)
            {
                if (!_live.TryGetValue(userId, out PunchWallet w))
                {
                    _saved.TryGetValue(userId, out string text);
                    w = PunchWallet.Load(text);
                    _live[userId] = w;
                }
                w.TopUp(Today);
                T result = use(w);
                string now = w.Save();
                if (!_saved.TryGetValue(userId, out string before) || before != now)
                {
                    _saved[userId] = now;
                    Save();
                }
                return result;
            }
        }

        private void Save()
        {
            if (_file == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                string tmp = _file + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_saved));
                File.Move(tmp, _file, true);
            }
            catch (Exception e) { _log?.LogError(e, "Couldn't save the Punch! wallets"); }
        }
    }
}
