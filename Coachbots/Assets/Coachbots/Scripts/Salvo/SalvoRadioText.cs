using System;
using System.Globalization;
using System.Text;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>
    /// Writes the message a gunner translation gets: who the gunner is, the current aim, the wind, where the last shot
    /// went and what the commander said. The fixed instructions (Prompts/salvo-gunner.md) are cached separately; this
    /// is the part that changes every call. Engine-free so hosts and checks see exactly what the model is told.
    /// </summary>
    public static class SalvoRadioText
    {
        public static string Describe(SalvoTranslationRequest r)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            string F(float v, string fmt = "0.#") => v.ToString(fmt, ci);
            var sb = new StringBuilder();
            sb.Append("Gunner: ").Append(SalvoGunners.Key(r.Personality)).Append('\n');
            sb.Append("Cannon: ").Append(string.IsNullOrEmpty(r.CannonName) ? "yours" : r.CannonName)
              .Append(" at x ").Append(F(r.MyX, "0")).Append(" (the map runs from x 0 on the left to x ").Append(F(r.MapWidth, "0")).Append(" on the right)\n");
            sb.Append("Current aim: angle ").Append(F(r.Aim.Angle)).Append(", power ").Append(F(r.Aim.Power)).Append("%\n");
            sb.Append("Weapon loaded: ").Append(r.Item).Append('\n');
            sb.Append("Wind this volley: ").Append(r.Wind.ToString("+0.0;-0.0;0", ci))
              .Append(r.Wind > 0.05f ? " (blowing to the right)" : r.Wind < -0.05f ? " (blowing to the left)" : " (calm)").Append('\n');

            if (!r.HasLastShot) sb.Append("Last shot: none yet this round\n");
            else
            {
                SalvoShotReport s = r.LastShot;
                sb.Append("Last shot (volley ").Append(s.Turn).Append(", wind ").Append(s.Wind.ToString("+0.0;-0.0;0", ci)).Append("): angle ")
                  .Append(F(s.Order.Angle)).Append(", power ").Append(F(s.Order.Power)).Append("%, ").Append(s.Order.Item).Append(" -> ");
                switch (s.Outcome)
                {
                    case SalvoShotOutcome.Smothered: sb.Append("burst in the dirt over us (we were buried; it blew some of the dirt off)"); break;
                    case SalvoShotOutcome.TimedOut: sb.Append("lost track of it"); break;
                    case SalvoShotOutcome.OffMap: sb.Append("flew off the ").Append(s.Landing.X <= 0f ? "left" : "right").Append(" edge of the map"); break;
                    default:
                    {
                        float dx = s.Landing.X - r.MyX;
                        sb.Append("came down at x ").Append(F(s.Landing.X, "0")).Append(" (").Append(F(MathF.Abs(dx), "0"))
                          .Append(dx >= 0 ? " to our right)" : " to our left)");
                        if (s.DirectHit >= 0) sb.Append(", a direct hit");
                        string near = NearestEnemy(r, s.Landing.X, out float off);
                        if (near != null && s.DirectHit < 0)
                            sb.Append("; nearest enemy there: ").Append(near).Append(", ").Append(F(MathF.Abs(off), "0")).Append(off < 0 ? " to the left of it" : " to the right of it");
                        break;
                    }
                }
                sb.Append('\n');
            }

            if (r.Others.Count > 0)
            {
                sb.Append("Other cannons:");
                foreach (SalvoRadioContact c in r.Others)
                {
                    sb.Append("\n- ").Append(c.Name).Append(c.Ally ? " (ally)" : " (enemy)");
                    if (!c.Alive) { sb.Append(", knocked out"); continue; }
                    sb.Append(" at x ").Append(F(c.X, "0")).Append(", health ").Append(F(c.Health, "0"));
                }
                sb.Append('\n');
            }
            sb.Append("\nThe commander says: \"").Append((r.Words ?? "").Trim().Replace("\"", "'")).Append('"');
            return sb.ToString();
        }

        private static string NearestEnemy(SalvoTranslationRequest r, float x, out float offset)
        {
            string name = null; offset = 0f; float best = float.MaxValue;
            foreach (SalvoRadioContact c in r.Others)
            {
                if (c.Ally || !c.Alive) continue;
                float d = MathF.Abs(x - c.X);
                if (d < best) { best = d; name = c.Name; offset = x - c.X; }
            }
            return name;
        }
    }
}
