using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Game updates (designer 2026-12-17): a friend build knows its own version (the second line of the baked server
    /// address asset, written by Editor/FriendBuild.cs). On the title screen it asks the server's /update/latest; when the
    /// server has a newer version the title offers UPDATE. That downloads the zip, checks its size and SHA-256, unpacks it
    /// to a temporary folder, and starts a small script that waits for the game to close, replaces the game folder's
    /// Coachbots_Data and files with the new ones (nothing else in the folder is touched), and starts the game again.
    /// Only in a Windows player with a baked version: never in the editor.
    /// <para>All work runs on background tasks; the viewer reads State each frame.</para>
    /// </summary>
    public sealed class GameUpdater : IDisposable
    {
        public enum Phase { Checking, Quiet, Available, Downloading, Installing, Failed }

        public volatile Phase State = Phase.Checking;
        public long Mine { get; }
        public long Latest { get; private set; }
        /// <summary>0..1 while downloading.</summary>
        public float Progress { get; private set; }
        public string Problem { get; private set; } = "";

        private readonly string _server;
        private readonly HttpClient _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private LatestInfo _latest;
        private string _newGame;

        private static readonly Regex ZipName = new Regex(@"^Coachbots-\d{1,18}\.zip$");
        private static readonly Regex Sha = new Regex(@"^[0-9a-f]{64}$");

        [Serializable]
        private sealed class LatestInfo { public long version; public string file; public string sha256; public long size; }

        /// <summary>This build's version from the baked asset's second line; 0 when it has none (the editor, older builds).</summary>
        public static long BakedVersion(TextAsset baked)
        {
            if (baked == null) return 0;
            string[] lines = baked.text.Split('\n');
            return lines.Length > 1 && long.TryParse(lines[1].Trim(), out long v) ? v : 0;
        }

        /// <summary>Null where updating can't work: the editor, other platforms, or a build without a version.</summary>
        public static GameUpdater StartFor(string serverBase, long mine)
        {
            if (Application.isEditor || Application.platform != RuntimePlatform.WindowsPlayer || mine <= 0) return null;
            return new GameUpdater(serverBase, mine);
        }

        private GameUpdater(string serverBase, long mine)
        {
            _server = serverBase.TrimEnd('/');
            Mine = mine;
            _ = Check();
        }

        private async Task Check()
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using HttpResponseMessage r = await _http.GetAsync(_server + "/update/latest", timeout.Token).ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) { State = Phase.Quiet; return; }
                string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                LatestInfo l = JsonUtility.FromJson<LatestInfo>(text);
                if (l == null || l.version <= 0 || l.file == null || !ZipName.IsMatch(l.file) || l.sha256 == null || !Sha.IsMatch(l.sha256)
                    || l.size <= 0 || l.size > 1L << 31) { State = Phase.Quiet; return; }
                _latest = l;
                Latest = l.version;
                State = l.version > Mine ? Phase.Available : Phase.Quiet;
            }
            catch (Exception) { State = Phase.Quiet; } // no server, no updates published, or an older server: say nothing
        }

        /// <summary>The game's own folder (where Coachbots.exe is) and its data folder's name.</summary>
        private static string GameFolder => Path.GetDirectoryName(Application.dataPath);
        private static string DataName => Path.GetFileName(Application.dataPath);
        private static string ExeName => DataName.EndsWith("_Data") ? DataName.Substring(0, DataName.Length - 5) + ".exe" : "Coachbots.exe";

        /// <summary>UPDATE pressed: download and unpack. When it's ready, Install starts the swap and the game quits.</summary>
        public void Begin()
        {
            if (State != Phase.Available && State != Phase.Failed) return;
            if (_latest == null) return;
            Problem = "";
            Progress = 0f;
            State = Phase.Downloading;
            _ = Download();
        }

        private async Task Download()
        {
            try
            {
                if (!CanWrite(GameFolder)) { Fail("CAN'T UPDATE IN THIS FOLDER  ·  MOVE THE COACHBOTS FOLDER TO YOUR DESKTOP AND TRY AGAIN"); return; }
                string work = Path.Combine(Path.GetTempPath(), "CoachbotsUpdate");
                if (Directory.Exists(work)) Directory.Delete(work, true);
                Directory.CreateDirectory(work);
                string zip = Path.Combine(work, _latest.file);

                using (HttpResponseMessage r = await _http.GetAsync(_server + "/update/" + _latest.file, HttpCompletionOption.ResponseHeadersRead, _cts.Token).ConfigureAwait(false))
                {
                    if (!r.IsSuccessStatusCode) { Fail($"THE SERVER DIDN'T HAVE THE UPDATE ({(int)r.StatusCode})"); return; }
                    using Stream from = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    using FileStream to = File.Create(zip);
                    var buf = new byte[1 << 16];
                    long got = 0;
                    int n;
                    while ((n = await from.ReadAsync(buf, 0, buf.Length, _cts.Token).ConfigureAwait(false)) > 0)
                    {
                        got += n;
                        if (got > _latest.size) { Fail("THE DOWNLOAD WAS THE WRONG SIZE"); return; }
                        await to.WriteAsync(buf, 0, n, _cts.Token).ConfigureAwait(false);
                        Progress = (float)got / _latest.size;
                    }
                    if (got != _latest.size) { Fail("THE DOWNLOAD STOPPED PARTWAY  ·  TRY AGAIN"); return; }
                }

                string sha;
                using (var hash = SHA256.Create())
                using (FileStream f = File.OpenRead(zip))
                    sha = string.Concat(hash.ComputeHash(f).Select(b => b.ToString("x2")));
                if (sha != _latest.sha256) { Fail("THE DOWNLOAD WAS DAMAGED  ·  TRY AGAIN"); return; }

                string unpacked = Path.Combine(work, "new");
                ZipFile.ExtractToDirectory(zip, unpacked);
                string game = Path.Combine(unpacked, "Coachbots");
                if (!File.Exists(Path.Combine(game, "Coachbots.exe")) || !Directory.Exists(Path.Combine(game, "Coachbots_Data")))
                { Fail("THE UPDATE ISN'T A COACHBOTS GAME FOLDER"); return; }
                _newGame = game;
                State = Phase.Installing;
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Fail("UPDATE FAILED: " + e.Message.ToUpperInvariant()); }
        }

        /// <summary>
        /// Once State is Installing: starts the swap script and returns true; the caller then quits the game. The script
        /// waits for this process to end, deletes the old data folder, copies the new game over the old folder and starts it.
        /// </summary>
        public bool Install()
        {
            if (State != Phase.Installing || _newGame == null) return false;
            try
            {
                string work = Path.GetDirectoryName(Path.GetDirectoryName(_newGame));
                string script = Path.Combine(work, "update.cmd");
                File.WriteAllText(script, string.Join("\r\n",
                    "@echo off",
                    "rem Coachbots update: waits for the game to close, puts the new version in its folder, starts it again.",
                    "set \"SRC=%~1\"",
                    "set \"DST=%~2\"",
                    "set \"EXE=%~3\"",
                    "set \"PID=%~4\"",
                    "set \"DATA=%~5\"",
                    ":wait",
                    "tasklist /FI \"PID eq %PID%\" /NH | \"%SystemRoot%\\System32\\find.exe\" \"%PID%\" >nul",
                    "if not errorlevel 1 ( ping -n 2 127.0.0.1 >nul & goto wait )",
                    "if exist \"%DST%\\%DATA%\" rmdir /s /q \"%DST%\\%DATA%\"",
                    "robocopy \"%SRC%\" \"%DST%\" /E /R:10 /W:1 /NFL /NDL /NJH /NJS /NP >nul",
                    "start \"\" \"%DST%\\%EXE%\"",
                    ""));
                string game = GameFolder;
                int pid = Process.GetCurrentProcess().Id;
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    $"/c \"\"{script}\" \"{_newGame}\" \"{game}\" \"{ExeName}\" {pid} \"{DataName}\"\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WorkingDirectory = work,
                };
                Process.Start(psi);
                return true;
            }
            catch (Exception e) { Fail("COULDN'T START THE UPDATE: " + e.Message.ToUpperInvariant()); return false; }
        }

        private static bool CanWrite(string folder)
        {
            try
            {
                string probe = Path.Combine(folder, ".update-check");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception) { return false; }
        }

        private void Fail(string problem)
        {
            Problem = problem;
            State = Phase.Failed;
        }

        public void Dispose()
        {
            _cts.Cancel();
            _http.Dispose();
        }
    }
}
