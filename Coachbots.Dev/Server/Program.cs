using System;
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
        /// Starts the server. Listens on localhost only (http://127.0.0.1:5280) unless --urls says otherwise: there are no
        /// accounts yet, so it shouldn't be reachable from other machines until sign-in exists.
        /// </summary>
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            if (builder.Configuration["urls"] == null) builder.WebHost.UseUrls("http://127.0.0.1:5280");
            builder.Logging.SetMinimumLevel(LogLevel.Information);
            builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
            var app = builder.Build();

            var lobby = new Lobby(app.Services.GetLogger("Lobby"));
            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
            app.MapGet("/", (HttpContext ctx) => ctx.Response.WriteAsync($"Coachbots server · protocol {Net.Codec.ProtocolVersion} · {lobby.RoomCount} rooms"));
            app.Map("/ws", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
                await new Connection(ws, lobby, app.Services.GetLogger("Connection")).RunAsync(ctx.RequestAborted);
            });
            app.Run();
        }

        private static ILogger GetLogger(this IServiceProvider services, string name) =>
            ((ILoggerFactory)services.GetService(typeof(ILoggerFactory))).CreateLogger(name);
    }
}
