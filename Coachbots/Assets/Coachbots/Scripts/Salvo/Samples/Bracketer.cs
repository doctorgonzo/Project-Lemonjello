using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>Sample gunner: basic shells only, walked in shot by shot. Buys a parachute, a digout and repair kits.</summary>
    public sealed class Bracketer : BracketingGunner
    {
        public override void OnShop(ISalvoShop shop)
        {
            if (shop.Count(SalvoItem.Parachute) == 0) shop.Buy(SalvoItem.Parachute);
            if (shop.Count(SalvoItem.Digout) == 0) shop.Buy(SalvoItem.Digout);
            while (shop.Count(SalvoItem.RepairKit) < 2 && shop.Buy(SalvoItem.RepairKit)) { }
        }
    }
}
