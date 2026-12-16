using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Coachbots.Net
{
    public sealed class SignInResult
    {
        public bool Ok;
        public string Token, UserId, Name, Error;
        public static SignInResult Fail(string why) => new SignInResult { Error = why };
    }

    /// <summary>
    /// Signing in to the game server. A browser sign-in (Google, Discord) works like this:
    /// <list type="number">
    /// <item>The game makes a secret (the verifier) and listens on a random port on this machine.</item>
    /// <item>It opens the browser at the server's /auth/start with that port and a hash of the secret.</item>
    /// <item>The player signs in with the provider; the server then sends the browser to http://127.0.0.1:port with a
    /// one-time ticket.</item>
    /// <item>The game swaps the ticket plus its secret for a session token.</item>
    /// </list>
    /// The ticket only ever reaches the machine that started the sign-in, and is useless without the secret.
    /// </summary>
    public sealed class AuthClient : IDisposable
    {
        public const string LoopbackPath = "/coachbots-auth";
        private readonly string _base;
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        /// <param name="httpBase">The server's address, in any form <see cref="NetClient.TryHttpBase"/> takes.</param>
        public AuthClient(string httpBase) { _base = NetClient.TryHttpBase(httpBase, out string b) ? b : (httpBase ?? "").TrimEnd('/'); }

        /// <summary>http(s) base of a server from any form of its address: wss://host/ws becomes https://host, ws://host:port/ws becomes http://host:port.</summary>
        public static string HttpBase(string wsUrl) => NetClient.HttpBase(wsUrl);

        /// <summary>Which sign-in methods the server offers: google, discord, and dev on a test server.</summary>
        public async Task<string[]> GetProviders()
        {
            string body = await _http.GetStringAsync(_base + "/auth/providers").ConfigureAwait(false);
            return body.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Starts a browser sign-in. Returns the address to open; <paramref name="completion"/> finishes when the browser comes back (or after 5 minutes).</summary>
        public string BeginBrowserSignIn(string provider, out Task<SignInResult> completion)
        {
            Cancel();
            string verifier = NewSecret(), challenge = Challenge(verifier);
            _cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            completion = WaitForTicket(_listener, verifier, _cts.Token);
            return $"{_base}/auth/start?provider={Uri.EscapeDataString(provider)}&port={port}&challenge={challenge}";
        }

        /// <summary>Sign-in without a browser, only on a server started for testing (--dev-auth).</summary>
        public async Task<SignInResult> DevSignIn(string name)
        {
            string verifier = NewSecret();
            Dictionary<string, string> r = await Post("/auth/dev", ("name", name), ("challenge", Challenge(verifier))).ConfigureAwait(false);
            if (!r.TryGetValue("ticket", out string ticket)) return SignInResult.Fail(r.TryGetValue("error", out string e) ? e : "dev sign-in failed");
            return await Redeem(ticket, verifier).ConfigureAwait(false);
        }

        public async Task SignOut(string token)
        {
            try { await Post("/auth/signout", ("token", token)).ConfigureAwait(false); } catch (Exception) { }
        }

        /// <summary>Stops waiting for a browser sign-in.</summary>
        public void Cancel()
        {
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
            try { _listener?.Stop(); } catch (Exception) { }
            _listener = null;
        }

        public void Dispose()
        {
            Cancel();
            _http.Dispose();
        }

        // ------------------------------------------------------------------ internals

        private async Task<SignInResult> WaitForTicket(TcpListener listener, string verifier, CancellationToken ct)
        {
            using (ct.Register(() => { try { listener.Stop(); } catch (Exception) { } }))
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        using (TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false))
                        {
                            client.ReceiveTimeout = 5000;
                            NetworkStream stream = client.GetStream();
                            string requestLine = await ReadLine(stream).ConfigureAwait(false);
                            // Read the rest of the request headers: closing with unread data resets the browser's connection.
                            for (int h = 0; h < 100 && (await ReadLine(stream).ConfigureAwait(false)).Length > 0; h++) { }
                            string target = requestLine.Split(' ').Length >= 2 ? requestLine.Split(' ')[1] : "";
                            if (!target.StartsWith(LoopbackPath))
                            {
                                await Respond(stream, "404 Not Found", "").ConfigureAwait(false);
                                continue;
                            }
                            Dictionary<string, string> q = Query(target);
                            if (q.TryGetValue("error", out string error))
                            {
                                await Respond(stream, "200 OK", Page("Sign-in didn't finish", "You can close this tab and try again in Coachbots.")).ConfigureAwait(false);
                                return SignInResult.Fail(error);
                            }
                            if (!q.TryGetValue("ticket", out string ticket)) { await Respond(stream, "400 Bad Request", "").ConfigureAwait(false); continue; }
                            SignInResult result = await Redeem(ticket, verifier).ConfigureAwait(false);
                            await Respond(stream, "200 OK", result.Ok
                                ? Page($"Signed in as {WebUtility.HtmlEncode(result.Name)}", "You can close this tab and go back to Coachbots.")
                                : Page("Sign-in failed", WebUtility.HtmlEncode(result.Error ?? ""))).ConfigureAwait(false);
                            return result;
                        }
                    }
                }
                catch (Exception) when (ct.IsCancellationRequested) { }
                catch (Exception e) { return SignInResult.Fail(e.Message); }
                finally { try { listener.Stop(); } catch (Exception) { } }
            }
            return SignInResult.Fail("sign-in timed out or was cancelled");
        }

        private async Task<SignInResult> Redeem(string ticket, string verifier)
        {
            Dictionary<string, string> r = await Post("/auth/redeem", ("ticket", ticket), ("verifier", verifier)).ConfigureAwait(false);
            if (r.TryGetValue("token", out string token))
                return new SignInResult { Ok = true, Token = token, UserId = r.TryGetValue("user", out string u) ? u : "", Name = r.TryGetValue("name", out string n) ? n : "" };
            return SignInResult.Fail(r.TryGetValue("error", out string e) ? e : "sign-in failed");
        }

        /// <summary>Posts a form; the server answers with key=value lines (values URL-encoded).</summary>
        private async Task<Dictionary<string, string>> Post(string path, params (string key, string value)[] fields)
        {
            var form = new List<KeyValuePair<string, string>>();
            foreach (var f in fields) form.Add(new KeyValuePair<string, string>(f.key, f.value ?? ""));
            using (HttpResponseMessage resp = await _http.PostAsync(_base + path, new FormUrlEncodedContent(form)).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                var d = ParseLines(body);
                if (!resp.IsSuccessStatusCode && !d.ContainsKey("error")) d["error"] = $"server answered {(int)resp.StatusCode}";
                return d;
            }
        }

        public static Dictionary<string, string> ParseLines(string body)
        {
            var d = new Dictionary<string, string>();
            foreach (string line in body.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq)] = Uri.UnescapeDataString(line.Substring(eq + 1));
            }
            return d;
        }

        private static Dictionary<string, string> Query(string target)
        {
            var d = new Dictionary<string, string>();
            int q = target.IndexOf('?');
            if (q < 0) return d;
            foreach (string part in target.Substring(q + 1).Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) d[Uri.UnescapeDataString(part.Substring(0, eq))] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
            }
            return d;
        }

        private static async Task<string> ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            var one = new byte[1];
            while (sb.Length < 4096 && await s.ReadAsync(one, 0, 1).ConfigureAwait(false) == 1)
            {
                if (one[0] == '\n') break;
                if (one[0] != '\r') sb.Append((char)one[0]);
            }
            return sb.ToString();
        }

        private static async Task Respond(Stream s, string status, string html)
        {
            byte[] body = Encoding.UTF8.GetBytes(html);
            byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            await s.WriteAsync(head, 0, head.Length).ConfigureAwait(false);
            await s.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
            await s.FlushAsync().ConfigureAwait(false);
        }

        public static string Page(string title, string text) =>
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Coachbots</title>" +
            "<style>body{background:#05060d;color:#d8f6ff;font-family:Consolas,monospace;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}" +
            "div{border:2px solid #22e6ff;box-shadow:0 0 24px #22e6ff66;padding:40px 56px;text-align:center}h1{color:#22e6ff;letter-spacing:4px;font-size:22px}</style></head>" +
            $"<body><div><h1>{title}</h1><p>{text}</p></div></body></html>";

        private static string NewSecret()
        {
            var b = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return B64Url(b);
        }

        public static string Challenge(string verifier)
        {
            using (var sha = SHA256.Create()) return B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
