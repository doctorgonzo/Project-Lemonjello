using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Coachbots.Dev
{
    public static partial class NetChecks
    {
        /// <summary>Game updates: the server hands out latest.json and the zip it names, and nothing else from the folder.</summary>
        public static void RunUpdates(Action<string, bool> check)
        {
            Console.WriteLine("== Game updates (the server's update folder)");
            using var oauth = new FakeOAuth();
            try { UpdatesOnline(check, oauth).GetAwaiter().GetResult(); }
            catch (Exception e) { check($"the update checks ran without an exception ({e.GetType().Name}: {e.Message})", false); }
        }

        private static async Task UpdatesOnline(Action<string, bool> check, FakeOAuth oauth)
        {
            using var data = new TempDir();
            string dir = Path.Combine(data.Path, "updates");
            Directory.CreateDirectory(dir);
            ServerProcess server = ServerProcess.Start(oauth, data.Path, out string why);
            check($"a server starts with an empty update folder{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                using var http = new HttpClient();
                HttpResponseMessage none = await http.GetAsync(server.HttpBase + "/update/latest");
                check($"with nothing published, /update/latest is 404 (got {(int)none.StatusCode})", none.StatusCode == HttpStatusCode.NotFound);

                // What the friend build writes.
                var bytes = new byte[200_000];
                new Random(5).NextBytes(bytes);
                const long version = 202612171200;
                string file = $"Coachbots-{version}.zip";
                File.WriteAllBytes(Path.Combine(dir, file), bytes);
                string sha = string.Concat(SHA256.HashData(bytes).Select(b => b.ToString("x2")));
                string json = $"{{\n  \"version\": {version},\n  \"file\": \"{file}\",\n  \"sha256\": \"{sha}\",\n  \"size\": {bytes.Length}\n}}\n";
                File.WriteAllText(Path.Combine(dir, "latest.json"), json);
                File.WriteAllText(Path.Combine(dir, "secret.txt"), "not for players");

                HttpResponseMessage latest = await http.GetAsync(server.HttpBase + "/update/latest");
                string got = await latest.Content.ReadAsStringAsync();
                check("a release appears without a restart: /update/latest gives the version, file and SHA-256, not cached",
                    latest.IsSuccessStatusCode && got == json && latest.Headers.CacheControl?.NoStore == true);

                byte[] zip = await http.GetByteArrayAsync(server.HttpBase + "/update/" + file);
                check($"the zip downloads whole ({zip.Length} bytes) and matches its SHA-256", zip.SequenceEqual(bytes));

                var range = new HttpRequestMessage(HttpMethod.Get, server.HttpBase + "/update/" + file);
                range.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1000, 1999);
                HttpResponseMessage part = await http.SendAsync(range);
                byte[] partBytes = await part.Content.ReadAsByteArrayAsync();
                check("a download can resume partway (range requests)", part.StatusCode == HttpStatusCode.PartialContent && partBytes.SequenceEqual(bytes.Skip(1000).Take(1000)));

                int[] refused = await Task.WhenAll(new[] { "secret.txt", "latest.json.tmp", "Coachbots-1.zip", "..%2Fsecret.txt", "Coachbots-202612171200.zip.tmp" }
                    .Select(async n => (int)(await http.GetAsync(server.HttpBase + "/update/" + n)).StatusCode));
                check($"nothing else in the folder can be downloaded ({string.Join(", ", refused)})", refused.All(c => c == 404));

                // A build made for another protocol waits for the server to be restarted on the same code.
                string With(int protocol) => json.Replace("\n}\n", $",\n  \"protocol\": {protocol}\n}}\n");
                File.WriteAllText(Path.Combine(dir, "latest.json"), With(Coachbots.Net.Codec.ProtocolVersion + 1));
                HttpResponseMessage held = await http.GetAsync(server.HttpBase + "/update/latest");
                File.WriteAllText(Path.Combine(dir, "latest.json"), With(Coachbots.Net.Codec.ProtocolVersion));
                HttpResponseMessage same = await http.GetAsync(server.HttpBase + "/update/latest");
                check($"a build for a newer protocol is held back until the server speaks it, and one for this protocol is offered ({(int)held.StatusCode}, {(int)same.StatusCode})",
                    held.StatusCode == HttpStatusCode.NotFound && same.IsSuccessStatusCode);

                File.Delete(Path.Combine(dir, file));
                HttpResponseMessage gone = await http.GetAsync(server.HttpBase + "/update/latest");
                check("a latest.json whose zip is missing isn't offered", gone.StatusCode == HttpStatusCode.NotFound);
            }
            finally { server.Dispose(); }
        }
    }
}
