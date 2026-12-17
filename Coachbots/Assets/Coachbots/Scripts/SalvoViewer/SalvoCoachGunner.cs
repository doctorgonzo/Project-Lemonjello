using System.Threading;
using System.Threading.Tasks;
using Coachbots.Salvo;
using Coachbots.Viewer;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// The AI gunner for local play: one call through the coach helper (Coachbots.Dev/CoachHost, op "salvo"), which holds
    /// the API key; the game never reads it. The game writes the radio message (SalvoRadioText) and the helper calls
    /// Claude Sonnet 5.5 with the gunner prompt. Replies arrive on the main thread (CoachLink.Poll each frame).
    /// </summary>
    public sealed class SalvoCoachGunner : ISalvoTranslator
    {
        private readonly CoachLink _link;
        public SalvoCoachGunner(CoachLink link) { _link = link; }

        public Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            var done = new TaskCompletionSource<SalvoTranslation>();
            _link.Send(new CoachHostRequest
            {
                op = "salvo", note = SalvoRadioText.Describe(req), angle = req.Aim.Angle, power = req.Aim.Power, model = req.Model, effort = req.Effort,
            }, r => done.TrySetResult(new SalvoTranslation
            {
                Ok = r.ok, Aim = new SalvoAim(r.angle, r.power), Reply = r.text ?? "", Error = r.error, Milliseconds = r.milliseconds,
                InputTokens = r.inputTokens, OutputTokens = r.outputTokens, CacheReadTokens = r.cacheReadTokens, CacheWriteTokens = r.cacheWriteTokens,
            }));
            return done.Task;
        }
    }
}
