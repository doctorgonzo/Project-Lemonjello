using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    public static class Program
    {
        /// <summary>
        /// Starts the server on http://localhost:5280 unless --urls says otherwise.
        /// Flags: --dev-auth (sign in under any name, and rooms may run fast: tests only), --data DIR (accounts file), --settings DIR (arena.json and salvo.json, the game settings; default DATA\settings), --updates DIR (game updates the friend build publishes; default DATA\updates),
        /// --public-url URL (the address browsers reach the server at, for sign-in redirects), --fake-orders (with --dev-auth:
        /// a keyword stand-in instead of Claude for live orders, for tests), --orders-per-hour N (with --dev-auth; default 60),
        /// --fake-coach (with --dev-auth: a deterministic stand-in instead of Claude for code rewrites, for tests),
        /// --rewrites-per-hour N, --break-seconds S, --late-seconds S (with --dev-auth; defaults 20, 150, 60).
        /// SALVO rooms: --fake-orders also swaps the SALVO gunner for a keyword stand-in; with --dev-auth, --salvo-clock S,
        /// --salvo-grace S, --salvo-shop S, --salvo-pause S (defaults 15, 4, 30, 1.5) and --gunner-orders-per-hour N (300).
        /// Punch! rooms: --fake-orders swaps the fighter's AI for the keyword reading; with --dev-auth, --punch-prefight S and --punch-break S (25, and the settings' BreakSeconds).
        /// Hosting (phase 8; these work with or without --dev-auth): --daily-cap USD (AI spending per day for all players
        /// together, default 10; 0 or less refuses every order and rewrite), --max-connections N (200),
        /// --max-connections-per-ip N (8), --max-rooms N (50), --rooms-per-user-hour N (20).
        /// With --dev-auth only: --spend-date YYYY-MM-DD (pretend it is that day, to check the budget's day change).
        /// Behind a Cloudflare tunnel the server still listens on http://localhost:5280; give the tunnel's address with
        /// --public-url https://your-domain (see run-public.ps1). GET /admin/status (this machine only) shows spend and load.
        /// Logs also go to DIR/logs/server-YYYYMMDD.log.
        /// Live orders and rewrites call Claude with ANTHROPIC_API_KEY from the server's environment; it never goes to players.
        /// Players' online bot libraries are kept under DIR/bots.
        /// Google/Discord sign-in reads GOOGLE_CLIENT_ID / GOOGLE_CLIENT_SECRET / DISCORD_CLIENT_ID / DISCORD_CLIENT_SECRET
        /// from the environment (Windows user environment too). Never put those in the repo.
        /// </summary>
        public static void Main(string[] args)
        {
            bool dev = args.Contains("--dev-auth");
            bool fakeOrders = dev && args.Contains("--fake-orders");
            bool fakeCoach = dev && args.Contains("--fake-coach");
            args = args.Where(a => a != "--dev-auth" && a != "--fake-orders" && a != "--fake-coach").ToArray();
            var builder = WebApplication.CreateBuilder(args);
            string urls = builder.Configuration["urls"] ?? "http://localhost:5280";
            builder.WebHost.UseUrls(urls);
            string data = Path.GetFullPath(builder.Configuration["data"] ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "data"));
            builder.Logging.SetMinimumLevel(LogLevel.Information);
            builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
            builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(data, "logs")));
            var app = builder.Build();
            DateTime started = DateTime.UtcNow;

            ILoggerFactory logs = (ILoggerFactory)app.Services.GetService(typeof(ILoggerFactory));
            ILogger hostLog = logs.CreateLogger("Host");
            // Game settings first: every match, room and default below is built from them.
            ServerSettings.Load(Path.GetFullPath(builder.Configuration["settings"] ?? Path.Combine(data, "settings")), logs.CreateLogger("Settings"));
            string publicUrl = (builder.Configuration["public-url"] ?? urls.Split(';')[0]).TrimEnd('/');
            if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out Uri pub) || (pub.Scheme != "http" && pub.Scheme != "https") || pub.AbsolutePath != "/" || pub.Query.Length > 0)
                throw new ArgumentException($"--public-url must be an address like https://play.example.com (got '{publicUrl}')");

            int Whole(string key, int fallback)
            {
                string v = builder.Configuration[key];
                if (v == null) return fallback;
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0) throw new ArgumentException($"--{key} must be a whole number, 0 or more (got '{v}')");
                return n;
            }
            decimal cap = 10m;
            string capText = builder.Configuration["daily-cap"];
            if (capText != null && !decimal.TryParse(capText, NumberStyles.Float, CultureInfo.InvariantCulture, out cap))
                throw new ArgumentException($"--daily-cap must be a number of dollars like 5 or 2.50 (got '{capText}')");
            Func<DateTime> clock = null;
            if (dev && DateTime.TryParseExact(builder.Configuration["spend-date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime pretend))
            {
                clock = () => pretend;
                hostLog.LogWarning("The AI budget's day is fixed at {Date} (tests only)", pretend.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }

            var auth = new Auth(builder.Configuration, data, publicUrl, dev, logs.CreateLogger("Auth"));
            int perHour = dev && int.TryParse(builder.Configuration["orders-per-hour"], out int n) && n > 0 ? n : 60;
            IOrderService orders = fakeOrders ? new FakeOrders() : new ClaudeOrders();
            int rewrites = dev && int.TryParse(builder.Configuration["rewrites-per-hour"], out int rw) && rw > 0 ? rw : Net.OnlineCoaching.RewritesPerHour;
            float breakSeconds = dev && float.TryParse(builder.Configuration["break-seconds"], NumberStyles.Float, CultureInfo.InvariantCulture, out float bs) && bs > 0 ? bs : Net.OnlineCoaching.BreakSeconds;
            float lateSeconds = dev && float.TryParse(builder.Configuration["late-seconds"], NumberStyles.Float, CultureInfo.InvariantCulture, out float ls) && ls > 0 ? ls : Net.OnlineCoaching.LateWaitSeconds;
            ICoachService coach = fakeCoach ? new FakeCoach() : new ClaudeCoach();
            var library = new BotLibrary(data, logs.CreateLogger("Library"));
            var spend = new SpendTracker(data, cap, logs.CreateLogger("Spend"), clock);
            var gate = new ConnectionGate(Whole("max-connections", 200), Whole("max-connections-per-ip", 8));
            var lobby = new Lobby(logs.CreateLogger("Lobby"), dev, orders, new OrderLimiter(perHour), coach, library, new OrderLimiter(rewrites), breakSeconds, lateSeconds, spend)
            {
                MaxRooms = Whole("max-rooms", 50), RoomsMade = new OrderLimiter(Whole("rooms-per-user-hour", 20)),
            };
            // SALVO: the fake gunner goes with the fake order translator; timings and the gunner limit change only on test servers.
            lobby.Gunners = fakeOrders ? new FakeGunners() : new ClaudeGunners();
            lobby.Corner = fakeOrders ? new FakeCornerText() : new ClaudeCornerText();
            float Secs(string key, float fallback) =>
                dev && float.TryParse(builder.Configuration[key], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= 0 ? v : fallback;
            var salvoSettings = new Coachbots.Salvo.SalvoConfig(); // the settings file's timings; the dev flags win on test servers
            lobby.SalvoClockSeconds = Secs("salvo-clock", salvoSettings.ShotClockSeconds);
            lobby.SalvoGraceSeconds = Secs("salvo-grace", salvoSettings.TranslationGraceSeconds);
            lobby.SalvoShopSeconds = Secs("salvo-shop", salvoSettings.ShopSeconds);
            lobby.SalvoAfterVolleySeconds = Secs("salvo-pause", salvoSettings.AfterVolleySeconds);
            lobby.Wallets = new PunchWallets(data, logs.CreateLogger("Wallets"), clock);
            lobby.PunchPreFightSeconds = Secs("punch-prefight", 25f);
            lobby.PunchBreakSeconds = Secs("punch-break", new Coachbots.Punch.PunchConfig().BreakSeconds);
            if (dev && int.TryParse(builder.Configuration["punch-fail-at"], out int failAt)) lobby.PunchFailAt = failAt;
            if (dev && int.TryParse(builder.Configuration["gunner-orders-per-hour"], out int gph) && gph > 0) lobby.GunnerOrders = new OrderLimiter(gph);
            if (fakeOrders) logs.CreateLogger("Orders").LogWarning("Live orders use the fake keyword translator (tests only).");
            if (fakeCoach) logs.CreateLogger("Coach").LogWarning("Code rewrites use the fake coach (tests only).");
            hostLog.LogInformation("Listening on {Urls}; players reach it at {PublicUrl}. Limits: {MaxConnections} connections ({PerIp} per address), {MaxRooms} rooms, {RoomsPerHour} new rooms per player per hour",
                urls, publicUrl, gate.MaxTotal, gate.MaxPerIp, lobby.MaxRooms, lobby.RoomsMade.PerHour);

            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
            app.MapGet("/", (HttpContext ctx) => ctx.Response.WriteAsync($"Coachbots server · protocol {Net.Codec.ProtocolVersion} · {lobby.RoomCount} rooms"));
            auth.Map(app);
            GameUpdates.Map(app, Path.GetFullPath(builder.Configuration["updates"] ?? Path.Combine(data, "updates")), logs.CreateLogger("Updates"));
            // The AI for local play: a build with no coach helper asks here, signed in, under the same limits as online.
            new LocalAi(auth, lobby, fakeOrders ? new FakeGunnerText() : new ClaudeGunnerText(), fakeOrders ? new FakeCornerText() : new ClaudeCornerText(), logs.CreateLogger("LocalAi")).Map(app);

            // For whoever runs the server, on this machine only: a request that came through the tunnel (or any proxy) gets
            // the same 404 as a page that doesn't exist. No names, tokens or keys in it. ?gc=1 runs the garbage collector
            // first, so botAssemblies.alive counts only bots really in use.
            app.MapGet("/admin/status", (HttpContext ctx) =>
            {
                if (!HostInfo.IsLocalOperator(ctx)) return Results.NotFound();
                (SpendTracker.Day day, decimal held) = spend.Status();
                int alive = BotLoads.Alive(ctx.Request.Query["gc"] == "1");
                return Results.Json(new
                {
                    server = "coachbots", protocol = Net.Codec.ProtocolVersion, publicUrl, devAuth = dev, fakeOrders, fakeCoach,
                    uptimeSeconds = (long)(DateTime.UtcNow - started).TotalSeconds,
                    spend = new
                    {
                        date = day.Date, dollars = day.Dollars, cap = spend.Cap, held, usedUp = day.Dollars + held >= spend.Cap,
                        calls = day.Calls, refused = day.Refused, warned = day.Warned,
                        byKind = day.ByKind.ToDictionary(kv => kv.Key, kv => new { calls = kv.Value.Calls, dollars = kv.Value.Dollars }),
                    },
                    rooms = lobby.RoomCount, maxRooms = lobby.MaxRooms, roomsPerUserHour = lobby.RoomsMade.PerHour,
                    connections = gate.Count, maxConnections = gate.MaxTotal, maxConnectionsPerIp = gate.MaxPerIp, addresses = gate.Addresses,
                    connectionsRefused = gate.Refused,
                    signedInUsers = gate.SignedInUsers, accounts = auth.AccountCount,
                    botAssemblies = new { alive, loadedEver = BotLoads.LoadedEver },
                });
            });

            ILogger connLog = logs.CreateLogger("Connection");
            app.Map("/ws", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                // No Origin check: the game is not a browser, and behind the tunnel the Host and Origin are the public ones.
                string ip = HostInfo.ClientIp(ctx);
                string full = gate.TryEnter(ip);
                using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
                if (full != null)
                {
                    connLog.LogInformation("Connection from {Ip} refused: {Why} ({Count} connected)", ip, full, gate.Count);
                    await Connection.TurnAway(ws, full);
                    return;
                }
                var connection = new Connection(ws, lobby, auth, connLog, ip);
                gate.Add(connection);
                try { await connection.RunAsync(ctx.RequestAborted); }
                finally { gate.Remove(connection); gate.Leave(ip); }
            });
            app.Run();
        }
    }
}
