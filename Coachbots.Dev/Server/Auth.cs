using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Coachbots.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    public sealed class User
    {
        public string Id { get; set; } = "";   // "google:123", "discord:456", "dev:name"
        public string Name { get; set; } = "";
        public DateTime Created { get; set; }
    }

    /// <summary>One OAuth provider (Google or Discord). Client id and secret come from configuration or environment variables, never the repo.</summary>
    public sealed class Provider
    {
        public string Key = "", ClientId = "", ClientSecret = "", AuthorizeUrl = "", TokenUrl = "", UserUrl = "", Scope = "", Extra = "";
        public Func<JsonElement, (string id, string name)> ReadUser;
        public bool Configured => ClientId.Length > 0 && ClientSecret.Length > 0;
    }

    /// <summary>
    /// Accounts, sign-in and sessions. Browser sign-in (see Net.AuthClient for the game's side):
    /// /auth/start → provider → /auth/callback/{provider} → the game's loopback port with a one-time ticket → /auth/redeem.
    /// Users and sessions are kept in data/accounts.json next to the server (never committed).
    /// </summary>
    public sealed class Auth
    {
        private static readonly TimeSpan SessionLife = TimeSpan.FromDays(30);
        private static readonly TimeSpan LoginLife = TimeSpan.FromMinutes(10);

        private sealed class Pending { public string Provider = "", Challenge = ""; public int Port; public DateTime Created; }
        private sealed class Ticket { public string UserId = "", Challenge = ""; public DateTime Created; }
        private sealed class Session { public string UserId { get; set; } = ""; public DateTime Expires { get; set; } }
        private sealed class Saved
        {
            public Dictionary<string, User> Users { get; set; } = new Dictionary<string, User>();
            public Dictionary<string, Session> Sessions { get; set; } = new Dictionary<string, Session>();
        }

        private readonly Dictionary<string, Provider> _providers = new Dictionary<string, Provider>();
        private readonly ConcurrentDictionary<string, Pending> _pending = new ConcurrentDictionary<string, Pending>();
        private readonly ConcurrentDictionary<string, Ticket> _tickets = new ConcurrentDictionary<string, Ticket>();
        private readonly object _lock = new object();
        private readonly Saved _saved;
        private readonly string _file;
        private readonly string _publicBase;
        private readonly ILogger _log;
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        public bool DevEnabled { get; }
        /// <summary>Accounts that have ever signed in.</summary>
        public int AccountCount { get { lock (_lock) return _saved.Users.Count; } }

        public Auth(IConfiguration cfg, string dataDir, string publicBase, bool dev, ILogger log)
        {
            _log = log; DevEnabled = dev; _publicBase = publicBase.TrimEnd('/');
            _providers["google"] = MakeProvider(cfg, "google", "GOOGLE",
                "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token", "https://openidconnect.googleapis.com/v1/userinfo",
                "openid profile", u => (Str(u, "sub"), Str(u, "given_name") ?? Str(u, "name")));
            _providers["google"].Extra = "&prompt=select_account"; // lets players pick between Google accounts
            _providers["discord"] = MakeProvider(cfg, "discord", "DISCORD",
                "https://discord.com/oauth2/authorize", "https://discord.com/api/oauth2/token", "https://discord.com/api/users/@me",
                "identify", u => (Str(u, "id"), Str(u, "global_name") ?? Str(u, "username")));

            Directory.CreateDirectory(dataDir);
            _file = Path.Combine(dataDir, "accounts.json");
            _saved = File.Exists(_file) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file)) ?? new Saved() : new Saved();
            foreach (var p in _providers.Values)
                _log.LogInformation("Sign-in with {Provider}: {State}", p.Key, p.Configured ? "ready" : "not set up (no client id/secret)");
            if (dev) _log.LogWarning("Dev sign-in is ON: anyone can sign in under any name. Tests only.");
            _log.LogInformation("Sign-in pages send browsers back to {PublicUrl}", _publicBase);
            if (!dev && !_publicBase.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !new Uri(_publicBase).IsLoopback)
                _log.LogWarning("The public address {PublicUrl} is not https: Google and Discord will refuse to send players back to it", _publicBase);
        }

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String && v.GetString().Length > 0 ? v.GetString() : null;

        /// <summary>Config key Auth:Google:ClientId (or env GOOGLE_CLIENT_ID, also read from the Windows user environment).</summary>
        private static Provider MakeProvider(IConfiguration cfg, string key, string env, string authorize, string token, string user, string scope,
            Func<JsonElement, (string, string)> read)
        {
            string Get(string name, string envName, string fallback) =>
                cfg[$"Auth:{key}:{name}"] ?? Env(envName) ?? fallback;
            return new Provider
            {
                Key = key, ClientId = Get("ClientId", env + "_CLIENT_ID", ""), ClientSecret = Get("ClientSecret", env + "_CLIENT_SECRET", ""),
                AuthorizeUrl = Get("AuthorizeUrl", null, authorize), TokenUrl = Get("TokenUrl", null, token), UserUrl = Get("UserUrl", null, user),
                Scope = scope, ReadUser = read,
            };
        }

        private static string Env(string name)
        {
            if (name == null) return null;
            string v = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(v) && OperatingSystem.IsWindows()) v = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            return string.IsNullOrEmpty(v) ? null : v;
        }

        // ------------------------------------------------------------------ sessions

        /// <summary>The signed-in user for a session token, or null.</summary>
        public User UserForToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            lock (_lock)
            {
                if (!_saved.Sessions.TryGetValue(token, out Session s)) return null;
                if (s.Expires < DateTime.UtcNow) { _saved.Sessions.Remove(token); Save(); return null; }
                return _saved.Users.TryGetValue(s.UserId, out User u) ? u : null;
            }
        }

        private User Upsert(string id, string name)
        {
            name = CleanName(name);
            lock (_lock)
            {
                if (!_saved.Users.TryGetValue(id, out User u)) _saved.Users[id] = u = new User { Id = id, Created = DateTime.UtcNow };
                u.Name = name;
                Save();
                return u;
            }
        }

        public static string CleanName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "") if (!char.IsControl(c) && sb.Length < 20) sb.Append(c);
            string s = sb.ToString().Trim();
            return s.Length == 0 ? "PLAYER" : s;
        }

        private string NewSession(string userId)
        {
            string token = Secret();
            lock (_lock)
            {
                foreach (string old in _saved.Sessions.Where(kv => kv.Value.Expires < DateTime.UtcNow).Select(kv => kv.Key).ToList()) _saved.Sessions.Remove(old);
                _saved.Sessions[token] = new Session { UserId = userId, Expires = DateTime.UtcNow + SessionLife };
                Save();
            }
            return token;
        }

        private void Save()
        {
            string tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_saved, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _file, true);
        }

        private static string Secret()
        {
            var b = new byte[32];
            RandomNumberGenerator.Fill(b);
            return AuthClient.B64Url(b);
        }

        private static bool ValidChallenge(string c) => c != null && c.Length >= 40 && c.Length <= 64 && c.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_');

        private void Sweep()
        {
            DateTime cut = DateTime.UtcNow - LoginLife;
            foreach (var kv in _pending) if (kv.Value.Created < cut) _pending.TryRemove(kv.Key, out _);
            foreach (var kv in _tickets) if (kv.Value.Created < cut) _tickets.TryRemove(kv.Key, out _);
        }

        private string IssueTicket(string userId, string challenge)
        {
            string t = Secret();
            _tickets[t] = new Ticket { UserId = userId, Challenge = challenge, Created = DateTime.UtcNow };
            return t;
        }

        // ------------------------------------------------------------------ endpoints

        private static IResult Lines(params (string key, string value)[] kv) =>
            Results.Text(string.Join("\n", kv.Select(p => $"{p.key}={Uri.EscapeDataString(p.value ?? "")}")) + "\n", "text/plain");

        private static IResult LinesStatus(int status, string error) =>
            Results.Text($"error={Uri.EscapeDataString(error)}\n", "text/plain", null, status);

        public void Map(WebApplication app)
        {
            app.MapGet("/auth/providers", () =>
            {
                var list = _providers.Values.Where(p => p.Configured).Select(p => p.Key).ToList();
                if (DevEnabled) list.Add("dev");
                return Results.Text(string.Join("\n", list) + "\n", "text/plain");
            });

            app.MapGet("/auth/start", (string provider, int port, string challenge) =>
            {
                Sweep();
                if (!_providers.TryGetValue(provider ?? "", out Provider p) || !p.Configured) return Results.Text("That sign-in method isn't set up on this server.", "text/plain", null, 400);
                if (port < 1024 || port > 65535 || !ValidChallenge(challenge)) return Results.BadRequest();
                string login = Secret();
                _pending[login] = new Pending { Provider = p.Key, Port = port, Challenge = challenge, Created = DateTime.UtcNow };
                string url = $"{p.AuthorizeUrl}?client_id={Uri.EscapeDataString(p.ClientId)}&redirect_uri={Uri.EscapeDataString(Callback(p))}" +
                             $"&response_type=code&scope={Uri.EscapeDataString(p.Scope)}&state={login}{p.Extra}";
                return Results.Redirect(url);
            });

            app.MapGet("/auth/callback/{provider}", async (string provider, HttpContext ctx) =>
            {
                string state = ctx.Request.Query["state"], code = ctx.Request.Query["code"], error = ctx.Request.Query["error"];
                if (state == null || !_pending.TryRemove(state, out Pending pending) || pending.Provider != provider)
                    return Results.Content(AuthClient.Page("Sign-in expired", "Start again from Coachbots."), "text/html");
                string back = $"http://127.0.0.1:{pending.Port}{AuthClient.LoopbackPath}";
                if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code)) return Results.Redirect($"{back}?error={Uri.EscapeDataString(error ?? "no code")}");
                try
                {
                    Provider p = _providers[provider];
                    (string id, string name) = await Exchange(p, code);
                    User u = Upsert($"{p.Key}:{id}", name);
                    _log.LogInformation("{User} ({UserId}) signed in with {Provider} from {Ip}", u.Name, u.Id, p.Key, HostInfo.ClientIp(ctx));
                    return Results.Redirect($"{back}?ticket={IssueTicket(u.Id, pending.Challenge)}");
                }
                catch (Exception e)
                {
                    _log.LogWarning("Sign-in with {Provider} failed: {Message}", provider, e.Message);
                    return Results.Redirect($"{back}?error={Uri.EscapeDataString("the provider refused the sign-in")}");
                }
            });

            app.MapPost("/auth/redeem", async (HttpContext ctx) =>
            {
                IFormCollection f = await ctx.Request.ReadFormAsync();
                string ticket = f["ticket"], verifier = f["verifier"];
                if (ticket == null || verifier == null || !_tickets.TryRemove(ticket, out Ticket t) || DateTime.UtcNow - t.Created > LoginLife)
                    return LinesStatus(400, "sign-in expired, try again");
                if (AuthClient.Challenge(verifier) != t.Challenge) return LinesStatus(400, "sign-in check failed");
                User u;
                lock (_lock) _saved.Users.TryGetValue(t.UserId, out u);
                if (u == null) return LinesStatus(400, "unknown account");
                return Lines(("token", NewSession(u.Id)), ("user", u.Id), ("name", u.Name));
            });

            app.MapPost("/auth/dev", async (HttpContext ctx) =>
            {
                if (!DevEnabled) return LinesStatus(404, "dev sign-in is off");
                IFormCollection f = await ctx.Request.ReadFormAsync();
                string name = CleanName(f["name"]), challenge = f["challenge"];
                if (!ValidChallenge(challenge)) return LinesStatus(400, "bad challenge");
                User u = Upsert("dev:" + name.ToLowerInvariant(), name);
                _log.LogInformation("{User} signed in with the dev sign-in from {Ip}", u.Name, HostInfo.ClientIp(ctx));
                return Lines(("ticket", IssueTicket(u.Id, challenge)));
            });

            app.MapPost("/auth/signout", async (HttpContext ctx) =>
            {
                IFormCollection f = await ctx.Request.ReadFormAsync();
                string token = f["token"];
                if (!string.IsNullOrEmpty(token)) lock (_lock) { if (_saved.Sessions.Remove(token)) Save(); }
                return Lines(("ok", "1"));
            });
        }

        private string Callback(Provider p) => $"{_publicBase}/auth/callback/{p.Key}";

        private async Task<(string id, string name)> Exchange(Provider p, string code)
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Callback(p),
                ["client_id"] = p.ClientId, ["client_secret"] = p.ClientSecret,
            });
            using HttpResponseMessage tokenResp = await _http.PostAsync(p.TokenUrl, form);
            string tokenBody = await tokenResp.Content.ReadAsStringAsync();
            if (!tokenResp.IsSuccessStatusCode) throw new InvalidOperationException($"token endpoint answered {(int)tokenResp.StatusCode}");
            using JsonDocument tokenDoc = JsonDocument.Parse(tokenBody);
            string access = tokenDoc.RootElement.GetProperty("access_token").GetString();

            using var req = new HttpRequestMessage(HttpMethod.Get, p.UserUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using HttpResponseMessage userResp = await _http.SendAsync(req);
            string userBody = await userResp.Content.ReadAsStringAsync();
            if (!userResp.IsSuccessStatusCode) throw new InvalidOperationException($"user endpoint answered {(int)userResp.StatusCode}");
            using JsonDocument userDoc = JsonDocument.Parse(userBody);
            (string id, string name) = p.ReadUser(userDoc.RootElement);
            if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("no account id from the provider");
            return (id, name ?? "PLAYER");
        }
    }
}
