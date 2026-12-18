using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// Game updates (designer 2026-12-17). Each friend build in Unity copies its zip into <c>data/updates</c> as
    /// <c>Coachbots-&lt;version&gt;.zip</c> and then writes <c>latest.json</c> naming it. Players' games ask
    /// <c>/update/latest</c> on the title screen and, when it's newer than they are, offer to download
    /// <c>/update/Coachbots-&lt;version&gt;.zip</c>, check it against the SHA-256 in latest.json and install it.
    /// The folder is read on every request, so a new release needs no server restart. Nothing else in the folder
    /// can be downloaded: only names of that exact shape.
    /// </summary>
    public static class GameUpdates
    {
        public const string LatestFile = "latest.json";
        private static readonly Regex ZipName = new Regex(@"^Coachbots-\d{1,18}\.zip$", RegexOptions.CultureInvariant);
        private static readonly Regex Sha = new Regex(@"^[0-9a-f]{64}$", RegexOptions.CultureInvariant);

        public static void Map(WebApplication app, string dir, ILogger log)
        {
            log.LogInformation("Game updates from {Dir}: {What}", dir, Describe(dir));

            app.MapGet("/update/latest", (HttpContext ctx) =>
            {
                ctx.Response.Headers.CacheControl = "no-store";
                string text = ReadLatest(dir, out _);
                return text == null ? Results.NotFound() : Results.Text(text, "application/json");
            });

            app.MapGet("/update/{file}", (string file, HttpContext ctx) =>
            {
                if (!ZipName.IsMatch(file)) return Results.NotFound();
                string path = Path.Combine(dir, file);
                if (!File.Exists(path)) return Results.NotFound();
                if (!ctx.Request.Headers.ContainsKey("Range")) log.LogInformation("Update {File} downloaded", file);
                return TypedResults.PhysicalFile(path, "application/zip", file, enableRangeProcessing: true);
            });
        }

        /// <summary>latest.json as stored, if it's well formed, its zip is there, and it was built for the protocol this
        /// server speaks; else null. A build made for another protocol is held back until the server is restarted on the
        /// same code (review 2026-12-18), so nobody downloads a game this server can't talk to; <paramref name="heldFor"/>
        /// is that build's protocol then, else 0. A latest.json without a protocol (older builds) is offered as before.</summary>
        public static string ReadLatest(string dir, out long version) => ReadLatest(dir, out version, out _);

        public static string ReadLatest(string dir, out long version, out int heldFor)
        {
            version = 0; heldFor = 0;
            try
            {
                string path = Path.Combine(dir, LatestFile);
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path);
                using JsonDocument doc = JsonDocument.Parse(text);
                JsonElement root = doc.RootElement;
                version = root.GetProperty("version").GetInt64();
                string file = root.GetProperty("file").GetString() ?? "";
                string sha = root.GetProperty("sha256").GetString() ?? "";
                long size = root.GetProperty("size").GetInt64();
                if (version <= 0 || !ZipName.IsMatch(file) || !Sha.IsMatch(sha) || size <= 0) return null;
                if (!File.Exists(Path.Combine(dir, file))) return null;
                if (root.TryGetProperty("protocol", out JsonElement p) && p.TryGetInt32(out int built) && built != Coachbots.Net.Codec.ProtocolVersion) { heldFor = built; return null; }
                return text;
            }
            catch (Exception) { return null; }
        }

        private static string Describe(string dir) =>
            ReadLatest(dir, out long v, out int held) != null ? "version " + v + " ready for players"
            : held != 0 ? $"version {v} is HELD BACK: it speaks protocol {held}, this server {Coachbots.Net.Codec.ProtocolVersion}. Restart the server on the same code to release it" : "none yet (a friend build in Unity puts one here)";
    }
}
