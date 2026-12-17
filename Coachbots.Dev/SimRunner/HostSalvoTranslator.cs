using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Salvo;

namespace Coachbots.Dev
{
    /// <summary>
    /// The gunner through the CoachHost helper process (Release build), sending the same op "salvo" line the SALVO
    /// screens' SalvoCoachGunner sends: note, angle, power. The helper holds the credentials, as it does for the game.
    /// </summary>
    public sealed class HostSalvoTranslator : ISalvoTranslator
    {
        public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            string dll = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CoachHost", "bin", "Release", "net10.0", "CoachHost.dll"));
            if (!File.Exists(dll)) return new SalvoTranslation { Ok = false, Error = "CoachHost isn't built in Release: " + dll };
            var psi = new ProcessStartInfo("dotnet", "\"" + dll + "\"")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = new UTF8Encoding(false),
            };
            using Process p = Process.Start(psi);
            p.StandardInput.WriteLine(JsonSerializer.Serialize(new { id = "1", op = "status" }));
            p.StandardInput.WriteLine(JsonSerializer.Serialize(new
            {
                id = "2", op = "salvo", note = SalvoRadioText.Describe(req), angle = req.Aim.Angle, power = req.Aim.Power, model = req.Model ?? "", effort = req.Effort ?? "",
            }));
            p.StandardInput.Flush();
            var result = new SalvoTranslation { Ok = false, Error = "no reply from CoachHost" };
            string line;
            while ((line = await p.StandardOutput.ReadLineAsync()) != null)
            {
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement r = doc.RootElement;
                string S(string k) => r.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                float F(string k) => r.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 0f;
                int I(string k) => r.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                bool B(string k) => r.TryGetProperty(k, out JsonElement v) && v.ValueKind == JsonValueKind.True;
                string id = S("id");
                if (id == "1") { Console.WriteLine("   helper status: credentials " + (B("hasCredentials") ? "present" : "MISSING")); continue; }
                if (id != "2") continue;
                result = new SalvoTranslation
                {
                    Ok = B("ok"), Aim = new SalvoAim(F("angle"), F("power")), Reply = S("text") ?? "", Error = S("error"),
                    Milliseconds = I("milliseconds"), InputTokens = I("inputTokens"), OutputTokens = I("outputTokens"),
                    CacheReadTokens = I("cacheReadTokens"), CacheWriteTokens = I("cacheWriteTokens"),
                    Model = string.IsNullOrEmpty(req.Model) ? "claude-sonnet-5-5" : req.Model,
                };
                break;
            }
            p.StandardInput.Close();
            if (!p.WaitForExit(5000)) p.Kill();
            return result;
        }
    }
}
