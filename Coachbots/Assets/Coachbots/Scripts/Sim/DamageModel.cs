using System;
using Coachbots.Api;

namespace Coachbots.Sim
{
    public readonly struct HitOutcome
    {
        public readonly bool Ricochet;
        /// <summary>Health removed from the part.</summary>
        public readonly float Damage;
        /// <summary>The part's armor after this hit.</summary>
        public readonly float ArmorAfter;
        public readonly float EffectiveArmor;

        public HitOutcome(bool ricochet, float damage, float armorAfter, float effectiveArmor)
        {
            Ricochet = ricochet; Damage = damage; ArmorAfter = armorAfter; EffectiveArmor = effectiveArmor;
        }
    }

    /// <summary>Angled + flat + ablative armor. See DESIGN.md.</summary>
    public static class DamageModel
    {
        /// <param name="cosAngle">Cosine of the angle between the shot and the surface normal. 1 = straight on.</param>
        public static HitOutcome Resolve(float damage, float armor, float armorWear, float cosAngle, float ricochetAngleDeg)
        {
            float ricochetCos = MathF.Cos(ricochetAngleDeg * ArenaMath.DegToRad);
            float effective = armor / MathF.Max(cosAngle, 0.05f);
            if (cosAngle <= ricochetCos)
                return new HitOutcome(true, 0f, armor, effective);

            float dealt = MathF.Max(0f, damage - effective);
            float armorAfter = MathF.Max(0f, armor - armorWear);
            return new HitOutcome(false, dealt, armorAfter, effective);
        }
    }
}
