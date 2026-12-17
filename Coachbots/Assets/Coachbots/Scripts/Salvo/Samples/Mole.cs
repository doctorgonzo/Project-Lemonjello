using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>
    /// Sample gunner: buries its target with dirt balls once it has the range, then pounds it while it can't shoot
    /// back. Carries digouts and a light shield.
    /// </summary>
    public sealed class Mole : BracketingGunner
    {
        public override void OnShop(ISalvoShop shop)
        {
            if (shop.Count(SalvoItem.Digout) == 0) shop.Buy(SalvoItem.Digout);
            while (shop.Count(SalvoItem.DirtBall) < 2 && shop.Buy(SalvoItem.DirtBall)) { }
            if (shop.Shield == 0f) shop.Buy(SalvoItem.LightShield);
        }

        protected override SalvoItem ChooseItem(ISalvoView v, SalvoCannonView target)
        {
            if (!target.Buried && LastMiss < 40f && v.Count(SalvoItem.DirtBall) > 0) return SalvoItem.DirtBall;
            return SalvoItem.Basic;
        }
    }
}
