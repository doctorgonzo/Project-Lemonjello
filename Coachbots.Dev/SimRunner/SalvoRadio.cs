using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Salvo;

namespace Coachbots.Dev
{
    /// <summary>The real gunner translator (one Claude call) behind the Salvo crew's translator interface.</summary>
    public sealed class ClaudeSalvoTranslator : ISalvoTranslator
    {
        private readonly SalvoGunnerTranslator _inner = new SalvoGunnerTranslator();

        public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            SalvoRadioResult r = await _inner.TranslateAsync(SalvoRadioText.Describe(req), req.Aim.Angle, req.Aim.Power, req.Model, req.Effort, ct);
            return new SalvoTranslation
            {
                Ok = r.Success, Aim = new SalvoAim(r.Angle, r.Power), Reply = r.Reply, Error = r.Error, Milliseconds = r.Milliseconds,
                InputTokens = r.InputTokens, OutputTokens = r.OutputTokens, CacheReadTokens = r.CacheReadTokens, CacheWriteTokens = r.CacheWriteTokens, Model = r.Model,
            };
        }
    }

    /// <summary>`salvo-radio [gunner] "words"`: one real gunner call on a sample situation. Spends money: run only when asked.</summary>
    public static class SalvoRadio
    {
        public static int Run(string[] args)
        {
            SalvoGunnerPersonality p = SalvoGunnerPersonality.OldVeteran;
            int i = 1;
            if (args.Length > 2)
            {
                SalvoGunnerPersonality? found = SalvoGunners.All.Cast<SalvoGunnerPersonality?>().FirstOrDefault(g => SalvoGunners.Key(g.Value) == args[1]);
                if (found.HasValue) { p = found.Value; i = 2; }
            }
            bool viaHost = args.Contains("--host");
            args = args.Where(a => a != "--host").ToArray();
            if (args.Length > 2 && i == 1) { SalvoGunnerPersonality? again = SalvoGunners.All.Cast<SalvoGunnerPersonality?>().FirstOrDefault(g => SalvoGunners.Key(g.Value) == args[1]); if (again.HasValue) { p = again.Value; i = 2; } }
            string words = args.Length > i ? string.Join(" ", args.Skip(i)) : "a bit more power";
            var req = new SalvoTranslationRequest
            {
                Personality = p, Words = words, CannonName = "Red", Aim = new SalvoAim(45f, 60f), Item = SalvoItem.Basic, Wind = 3.5f,
                MyX = 600f, MyY = 280f, Turn = 3, HasLastShot = true,
                LastShot = new SalvoShotReport(2, SalvoOrder.Shot(45f, 60f), -2f, SalvoShotOutcome.Landed, new Vec2(1310f, 240f), -1),
                Others = new[] { new SalvoRadioContact("Blue", 1500f, 300f, 70f, true, false) },
            };
            Console.WriteLine(SalvoGunnerTranslator.SystemPrompt.Length + " chars of instructions, then:\n" + SalvoRadioText.Describe(req) + "\n");
            SalvoTranslation t = (viaHost ? (ISalvoTranslator)new HostSalvoTranslator() : new ClaudeSalvoTranslator()).TranslateAsync(req).GetAwaiter().GetResult();
            decimal cost = AiPricing.Cost(t.Model, t.InputTokens, t.OutputTokens, t.CacheReadTokens, t.CacheWriteTokens);
            Console.WriteLine(t.Ok ? $"-> {t.Aim}  \"{t.Reply}\"  ({t.Milliseconds} ms, ${cost:0.0000})" : $"-> failed: {t.Error}");
            return t.Ok ? 0 : 1;
        }
    }
}
