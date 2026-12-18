using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>
    /// Sample gunner: goes for whoever is strongest. Spends everything on big shells and fires them once its shots land
    /// close. Lobs high.
    /// </summary>
    public sealed class Bombardier : BracketingGunner
    {
        protected override float TargetScore(ISalvoView v, SalvoCannonView c) => -(c.Health + c.Shield) + base.TargetScore(v, c) * 0.001f;

        public override void OnShop(ISalvoShop shop)
        {
            if (shop.Money >= shop.Price(SalvoItem.Nuke) + shop.Price(SalvoItem.Heavy)) shop.Buy(SalvoItem.Nuke);
            while (shop.Buy(SalvoItem.Heavy)) { }
        }

        protected override float BaseAngle(ISalvoView v, SalvoCannonView target) => 65f;

        protected override SalvoItem ChooseItem(ISalvoView v, SalvoCannonView target)
        {
            if (LastMiss > 120f) return SalvoItem.Basic;
            if (v.Count(SalvoItem.Nuke) > 0) return SalvoItem.Nuke;
            if (v.Count(SalvoItem.Heavy) > 0) return SalvoItem.Heavy;
            return SalvoItem.Basic;
        }
    }
}
