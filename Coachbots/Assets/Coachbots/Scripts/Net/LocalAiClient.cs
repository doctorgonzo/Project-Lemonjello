using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Coachbots.Net
{
    /// <summary>
    /// The AI for local play on a machine with no coach helper (a friend's build has no helper and no API key): the game
    /// asks the game server instead, with the player's sign-in (designer 2026-12-17: "playing in offline mode still uses
    /// the real ai"). Requests and replies are the helper's own JSON (see CoachLink), sent to POST /ai. A quick request
    /// (a sample's source, a live order, a SALVO gunner order) is answered at once. A rewrite takes minutes, so the server
    /// starts a job and this asks GET /ai/job/ID about once a second until it is done: short, plain requests that any
    /// proxy passes on, with no long-held connection to time out.
    /// This class never reads the JSON: the server says in two headers whether a job started and whether an answer is
    /// progress or the result, so the game and the checks share it without a JSON library.
    /// </summary>
    public sealed class LocalAiClient : IDisposable
    {
        public const string Path = "/ai", JobPath = "/ai/job/";
        /// <summary>On the answer to a rewrite request: the job to ask about.</summary>
        public const string JobHeader = "X-Coachbots-Job";
        /// <summary>On the answer about a job: <see cref="Progress"/> while it runs, <see cref="Result"/> when it is over.</summary>
        public const string StateHeader = "X-Coachbots-State";
        public const string Progress = "progress", Result = "result";

        private readonly string _base;
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };

        /// <summary>How often a running rewrite is asked about.</summary>
        public float PollSeconds = 1f;
        /// <summary>Failed asks in a row before a running rewrite is given up on.</summary>
        public int MaxMisses = 8;

        /// <param name="httpBase">The server's address, in any form <see cref="NetClient.TryHttpBase"/> takes.</param>
        public LocalAiClient(string httpBase) { _base = NetClient.TryHttpBase(httpBase, out string b) ? b : (httpBase ?? "").TrimEnd('/'); }

        /// <summary>
        /// Sends one request and returns the result as JSON. Never throws: a failure comes back as a result with ok false
        /// and an error for the player. <paramref name="onProgress"/> gets each new progress line of a rewrite (on a
        /// background thread). Cancelling stops the wait and tells the server to stop the rewrite.
        /// </summary>
        public async Task<string> Send(string token, string requestJson, Action<string> onProgress, CancellationToken cancel = default)
        {
            string job = null;
            try
            {
                string body;
                using (var post = new HttpRequestMessage(HttpMethod.Post, _base + Path))
                {
                    post.Content = new StringContent(requestJson ?? "", Encoding.UTF8, "application/json");
                    post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? "");
                    using (HttpResponseMessage r = await _http.SendAsync(post, cancel).ConfigureAwait(false))
                    {
                        body = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                        job = Header(r, JobHeader);
                        if (job == null) return Answer(r, body);
                    }
                }

                int misses = 0;
                string last = null;
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.05f, PollSeconds)), cancel).ConfigureAwait(false);
                    try
                    {
                        using (var get = new HttpRequestMessage(HttpMethod.Get, _base + JobPath + Uri.EscapeDataString(job)))
                        {
                            get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? "");
                            using (HttpResponseMessage r = await _http.SendAsync(get, cancel).ConfigureAwait(false))
                            {
                                string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (Header(r, StateHeader) != Progress) return Answer(r, text);
                                misses = 0;
                                if (text != last) { last = text; onProgress?.Invoke(text); }
                            }
                        }
                    }
                    catch (Exception e) when (!cancel.IsCancellationRequested && (e is HttpRequestException || e is OperationCanceledException))
                    {
                        // One lost ask isn't a lost rewrite: the job keeps running on the server.
                        if (++misses >= MaxMisses) return Failure("lost the server while the AI was working");
                    }
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                if (job != null) _ = TellServerToStop(token, job);
                return Failure("cancelled");
            }
            catch (OperationCanceledException) { return Failure("the server took too long to answer"); }
            catch (Exception e) { return Failure("couldn't reach the server (" + e.GetBaseException().Message + ")"); }
        }

        private async Task TellServerToStop(string token, string job)
        {
            try
            {
                using (var post = new HttpRequestMessage(HttpMethod.Post, _base + Path))
                {
                    post.Content = new StringContent("{\"op\":\"cancel\",\"target\":\"" + Escape(job) + "\"}", Encoding.UTF8, "application/json");
                    post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? "");
                    using (await _http.SendAsync(post).ConfigureAwait(false)) { }
                }
            }
            catch (Exception) { /* the rewrite ends by itself on the server's own time limit */ }
        }

        private static string Header(HttpResponseMessage r, string name)
        {
            if (!r.Headers.TryGetValues(name, out IEnumerable<string> values)) return null;
            foreach (string v in values) if (!string.IsNullOrEmpty(v)) return v;
            return null;
        }

        /// <summary>The server's JSON when it sent some; otherwise a failure that says what the answer means.</summary>
        private static string Answer(HttpResponseMessage r, string body)
        {
            if (body != null && body.TrimStart().StartsWith("{", StringComparison.Ordinal)) return body;
            int code = (int)r.StatusCode;
            if (code == 401) return Failure(SignInAgain);
            if (code == 404) return Failure("this server doesn't offer the AI for local play (it needs updating)");
            return Failure("the server answered with error " + code);
        }

        /// <summary>What the player reads when the server doesn't know their sign-in (any more).</summary>
        public const string SignInAgain = "the server doesn't know your sign-in: sign in again under PLAY ONLINE";

        /// <summary>A result that failed, in the helper's JSON.</summary>
        public static string Failure(string error) => "{\"type\":\"result\",\"ok\":false,\"error\":\"" + Escape(error) + "\"}";

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public void Dispose() => _http.Dispose();
    }
}
