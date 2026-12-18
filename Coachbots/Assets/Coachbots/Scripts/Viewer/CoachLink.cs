using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Net;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Coachbots.Viewer
{
    [Serializable]
    public sealed class CoachHostRequest
    {
        public string id, op, target, name, botName, code, summary, note, model, effort;
        public List<string> previousNotes = new List<string>();
        // Live orders in force (op "order").
        public string stance, flank, cover, targetPart, pickups, repairFirst, zone, energy;
        public float preferredRange, retreatBelow;
        // SALVO (op "salvo"): the gunner's aim before the words; the reply carries the new aim.
        public float angle, power;
    }

    [Serializable]
    public sealed class CoachHostReply
    {
        public string id, type, text, code, changes, error, assemblyBase64, botTypeName;
        public bool ok, hasCredentials;
        public int attempts;
        public long inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens;
        public List<string> compileErrors = new List<string>();
        // Op "order": the new orders, and text = the robot's reply. energy: a preset to switch to, or "keep".
        public string stance, flank, cover, targetPart, pickups, repairFirst, zone, energy;
        public float preferredRange, retreatBelow;
        public float angle, power;
        // Punch! (op "punch"): the boxer's new plan as wire names (PunchVoice.FromWire checks them) and the reply it picked.
        public string guard, aggression, punchTarget, range, tempo, focus, replyId;
        /// <summary>Punch! head movement (phase 9).</summary>
        public string headMove;
        public string dirty, foul, complain, showboat;
        /// <summary>Punch! combinations: mixed, singles or combos, and a called combination ("jab cross").</summary>
        public string combo, pattern;
        /// <summary>Punch! between rounds (op "punch-break"): the fighter's answer in its own words, and as phonemes.</summary>
        public string say, sayPhonemes;
        public int getUpAt = -1;
        public long milliseconds;
    }

    /// <summary>
    /// Talks to the coach helper process (Coachbots.Dev/CoachHost), which calls Claude and compiles
    /// bots in the sandbox. One JSON object per line each way. The API key is passed through from
    /// the environment to the helper and never read or stored by the game itself.
    /// On a machine with no helper (a friend's build) the same requests go to the game server instead, with the player's
    /// sign-in (designer 2026-12-17: "playing in offline mode still uses the real ai"): see <see cref="Server"/>.
    /// </summary>
    public sealed class CoachLink : IDisposable
    {
        private Process _process;
        private Thread _reader;
        private readonly ConcurrentQueue<string> _incoming = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _stderr = new ConcurrentQueue<string>();
        private readonly Dictionary<string, Action<CoachHostReply>> _onProgress = new Dictionary<string, Action<CoachHostReply>>();
        private readonly Dictionary<string, Action<CoachHostReply>> _onResult = new Dictionary<string, Action<CoachHostReply>>();
        private int _nextId;

        // No helper on this machine: the game server answers instead (LocalAiClient). Replies wait here for Poll().
        private LocalAiClient _remote;
        private string _remoteBase, _remoteToken;
        private CancellationTokenSource _remoteStop;
        private readonly Dictionary<string, CancellationTokenSource> _remoteAsks = new Dictionary<string, CancellationTokenSource>();
        private readonly ConcurrentQueue<(string id, string json, bool final)> _remoteIn = new ConcurrentQueue<(string, string, bool)>();

        /// <summary>
        /// Where to ask when this machine has no helper: the game server's address and the signed-in session (token null
        /// when not signed in). Set by whoever owns the link; called on the main thread only. Null: no server to ask.
        /// </summary>
        public Func<(string serverBase, string token)> Server;

        /// <summary>
        /// Ask the server even when this machine has a helper: how the developer tries, in the editor, what a friend's
        /// build does.
        /// </summary>
        public bool ServerOnly;

        /// <summary>True when requests go to the game server instead of a helper on this machine.</summary>
        public bool UsingServer { get; private set; }

        /// <summary>What a build says where the AI would be when nobody is signed in (my call on the wording).</summary>
        public const string SignInMessage = "THE AI NEEDS A SIGN-IN  \u00b7  SIGN IN UNDER PLAY ONLINE, THEN COME BACK";

        /// <summary>
        /// What a build without the developer's tools says where offline coaching would be (designer 2026-12-16): the helper,
        /// the .NET SDK and the API key live on the developer's machine and are never part of a build.
        /// </summary>
        public const string NoHelperMessage = "COACHING OFFLINE NEEDS THE DEVELOPER SETUP  \u00b7  PLAY ONLINE TO COACH";

        /// <summary>Why the helper can't run, or null when it's fine.</summary>
        public string Problem { get; private set; }
        public bool Running => _process != null && !_process.HasExited;
        public string HostPath { get; private set; }

        /// <summary>
        /// Starts the helper if it isn't running; with no helper on this machine, checks the server can be asked instead.
        /// Returns false (with Problem set) if neither works.
        /// </summary>
        public bool EnsureRunning()
        {
            if (Server != null && ServerOnly) return EnsureServer();
            if (Running) return true;
            HostPath = FindHost();
            if (HostPath == null && Server != null) return EnsureServer();
            UsingServer = false;
            if (HostPath == null)
            {
                Problem = Application.isEditor ? "The coach helper isn't built. In a terminal run:  dotnet build -c Release Coachbots.Dev/CoachHost" : NoHelperMessage;
                return false;
            }
            try
            {
                var psi = new ProcessStartInfo("dotnet", $"\"{HostPath}\"")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                    WorkingDirectory = Path.GetDirectoryName(HostPath),
                };
                // A key set for the user after Unity started isn't in Unity's environment yet; hand it on from the user's settings.
                PassThroughFromUserEnvironment(psi, "ANTHROPIC_API_KEY");
                PassThroughFromUserEnvironment(psi, "ANTHROPIC_AUTH_TOKEN");

                _process = Process.Start(psi);
                var stdout = _process.StandardOutput;
                _reader = new Thread(() =>
                {
                    try { string line; while ((line = stdout.ReadLine()) != null) _incoming.Enqueue(line); }
                    catch (Exception) { /* process ended */ }
                }) { IsBackground = true, Name = "CoachHost reader" };
                _reader.Start();
                _process.ErrorDataReceived += (_, e) => { if (e.Data != null) _stderr.Enqueue(e.Data); };
                _process.BeginErrorReadLine();
                Problem = null;
                return true;
            }
            catch (Exception e)
            {
                Problem = Application.isEditor ? "Couldn't start the coach helper (is the .NET SDK installed and on PATH?): " + e.Message : NoHelperMessage;
                _process = null;
                return false;
            }
        }

        private bool EnsureServer()
        {
            (string serverBase, string token) = Server();
            if (string.IsNullOrEmpty(serverBase) || string.IsNullOrEmpty(token))
            {
                UsingServer = false;
                Problem = SignInMessage;
                return false;
            }
            if (_remote == null || serverBase != _remoteBase)
            {
                _remote?.Dispose();
                _remote = new LocalAiClient(serverBase);
                _remoteBase = serverBase;
            }
            _remoteStop ??= new CancellationTokenSource();
            _remoteToken = token;
            UsingServer = true;
            Problem = null;
            return true;
        }

        private static void PassThroughFromUserEnvironment(ProcessStartInfo psi, string name)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))) return;
            try
            {
                string v = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
                if (!string.IsNullOrEmpty(v)) psi.EnvironmentVariables[name] = v;
            }
            catch (Exception) { /* not on Windows, or not allowed: the helper falls back to its own lookup */ }
        }

        private static string FindHost()
        {
            // The helper sits beside the Unity project in the repo. A build on a friend's machine has no such folder
            // (and may sit at the top of a drive, with no folder above it at all): then there is simply no helper.
            try
            {
                DirectoryInfo above = Directory.GetParent(Application.dataPath)?.Parent;
                if (above == null) return null;
                string dev = Path.Combine(above.FullName, "Coachbots.Dev", "CoachHost", "bin");
                foreach (string config in new[] { "Release", "Debug" })
                {
                    string p = Path.Combine(dev, config, "net10.0", "CoachHost.dll");
                    if (File.Exists(p)) return p;
                }
            }
            catch (Exception) { /* an odd path or no access: no helper */ }
            return null;
        }

        /// <summary>Sends a request. Callbacks run on the main thread during Poll().</summary>
        public string Send(CoachHostRequest req, Action<CoachHostReply> onResult, Action<CoachHostReply> onProgress = null)
        {
            req.id = (++_nextId).ToString();
            if (!EnsureRunning())
            {
                onResult?.Invoke(new CoachHostReply { id = req.id, type = "result", ok = false, error = Problem });
                return req.id;
            }
            if (onResult != null) _onResult[req.id] = onResult;
            if (onProgress != null) _onProgress[req.id] = onProgress;
            if (UsingServer)
            {
                // The server answers on a background thread; Poll() hands the replies over on the main thread.
                string id = req.id, json = JsonUtility.ToJson(req), token = _remoteToken;
                LocalAiClient client = _remote;
                var ask = CancellationTokenSource.CreateLinkedTokenSource(_remoteStop.Token);
                _remoteAsks[id] = ask;
                CancellationToken stop = ask.Token;
                Task.Run(async () =>
                {
                    string result = await client.Send(token, json, p => _remoteIn.Enqueue((id, p, false)), stop).ConfigureAwait(false);
                    _remoteIn.Enqueue((id, result, true));
                });
                return req.id;
            }
            try
            {
                _process.StandardInput.WriteLine(JsonUtility.ToJson(req));
                _process.StandardInput.Flush();
            }
            catch (Exception e)
            {
                _onResult.Remove(req.id); _onProgress.Remove(req.id);
                onResult?.Invoke(new CoachHostReply { id = req.id, type = "result", ok = false, error = "Lost the coach helper: " + e.Message });
            }
            return req.id;
        }

        /// <summary>Stops a request: nothing more is heard about it, and whoever is working on it is told to stop.</summary>
        public void Cancel(string id)
        {
            if (id == null) return;
            _onResult.Remove(id);
            _onProgress.Remove(id);
            if (_remoteAsks.TryGetValue(id, out CancellationTokenSource ask)) ask.Cancel(); // the client tells the server
            else if (Running) Send(new CoachHostRequest { op = "cancel", target = id }, null);
        }

        /// <summary>Delivers replies that arrived since the last call. Call once per frame.</summary>
        public void Poll()
        {
            while (_stderr.TryDequeue(out string err)) Debug.LogWarning("[CoachHost] " + err);
            while (_remoteIn.TryDequeue(out (string id, string json, bool final) m))
            {
                CoachHostReply r;
                try { r = JsonUtility.FromJson<CoachHostReply>(m.json); }
                catch (Exception) { r = null; }
                if (r == null)
                {
                    if (!m.final) continue;
                    r = new CoachHostReply { ok = false, error = "The server's answer couldn't be read." };
                }
                r.id = m.id;
                r.type = m.final ? "result" : "progress";
                if (m.final && _remoteAsks.TryGetValue(r.id, out CancellationTokenSource ask)) { _remoteAsks.Remove(r.id); ask.Dispose(); }
                if (!m.final) { if (_onProgress.TryGetValue(r.id, out var p)) p(r); continue; }
                _onProgress.Remove(r.id);
                if (_onResult.TryGetValue(r.id, out var done)) { _onResult.Remove(r.id); done(r); }
            }
            while (_incoming.TryDequeue(out string line))
            {
                CoachHostReply r;
                try { r = JsonUtility.FromJson<CoachHostReply>(line); }
                catch (Exception e) { Debug.LogWarning("Bad reply from the coach helper: " + e.Message); continue; }
                if (r == null || r.id == null) continue;
                if (r.type == "progress") { if (_onProgress.TryGetValue(r.id, out var p)) p(r); continue; }
                _onProgress.Remove(r.id);
                if (_onResult.TryGetValue(r.id, out var done)) { _onResult.Remove(r.id); done(r); }
            }

            // If the helper died with requests outstanding, fail them instead of waiting forever.
            if (_process != null && _process.HasExited && _incoming.IsEmpty && _onResult.Count > 0)
            {
                var pending = new List<KeyValuePair<string, Action<CoachHostReply>>>(_onResult);
                _onResult.Clear(); _onProgress.Clear();
                foreach (var kv in pending) kv.Value(new CoachHostReply { id = kv.Key, type = "result", ok = false, error = "The coach helper stopped unexpectedly." });
            }
        }

        public void Dispose()
        {
            if (_remoteStop != null) { _remoteStop.Cancel(); _remoteStop.Dispose(); _remoteStop = null; }
            if (_remote != null) { _remote.Dispose(); _remote = null; }
            UsingServer = false;
            if (_process == null) return;
            try
            {
                if (!_process.HasExited)
                {
                    _process.StandardInput.Close();
                    if (!_process.WaitForExit(1500)) _process.Kill();
                }
            }
            catch (Exception) { /* already gone */ }
            _process.Dispose();
            _process = null;
        }
    }
}
