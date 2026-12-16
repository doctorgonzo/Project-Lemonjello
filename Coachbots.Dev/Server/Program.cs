using System;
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
        /// Starts the server on http://localhost:5280 unless --urls says otherwise (this machine only, for now).
        /// Flags: --dev-auth (sign in under any name, and rooms may run fast: tests only), --data DIR (accounts file),
        /// --public-url URL (the address browsers reach the server at, for sign-in redirects).
        /// Google/Discord sign-in reads GOOGLE_CLIENT_ID / GOOGLE_CLIENT_SECRET / DISCORD_CLIENT_ID / DISCORD_CLIENT_SECRET
        /// from the environment (Windows user environment too). Never put those in the repo.
        /// </summary>
        public static void Main(string[] args)
        {
            bool dev = args.Contains("--dev-auth");
            args = args.Where(a => a != "--dev-auth").ToArray();
            var builder = WebApplication.CreateBuilder(args);
            string urls = builder.Configuration["urls"] ?? "http://localhost:5280";
            builder.WebHost.UseUrls(urls);
            builder.Logging.SetMinimumLevel(LogLevel.Information);
            builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
            var app = builder.Build();

            ILoggerFactory logs = (ILoggerFactory)app.Services.GetService(typeof(ILoggerFactory));
            string data = builder.Configuration["data"] ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "data");
            string publicUrl = builder.Configuration["public-url"] ?? urls.Split(';')[0];
            var auth = new Auth(builder.Configuration, Path.GetFullPath(data), publicUrl, dev, logs.CreateLogger("Auth"));
            var lobby = new Lobby(logs.CreateLogger("Lobby"), dev);

            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
            app.MapGet("/", (HttpContext ctx) => ctx.Response.WriteAsync($"Coachbots server · protocol {Net.Codec.ProtocolVersion} · {lobby.RoomCount} rooms"));
            auth.Map(app);
            app.Map("/ws", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
                await new Connection(ws, lobby, auth, logs.CreateLogger("Connection")).RunAsync(ctx.RequestAborted);
            });
            app.Run();
        }
    }
}
