using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>
    /// Sample gunner: basic shells only, walked in shot by shot. Starts on the nearest cannon and holds a grudge: whoever
    /// hits it gets its full attention. Buys a parachute, a digout and repair kits.
    /// </summary>
    public sealed class Bracketer : BracketingGunner
    {
        protected override int Switch(ISalvoView v)
        {
            int foe = v.LastHitBy;
            return foe >= 0 && v.Cannons[foe].Alive ? foe : Target;
        }

        public override void OnShop(ISalvoShop shop)
        {
            if (shop.Count(SalvoItem.Parachute) == 0) shop.Buy(SalvoItem.Parachute);
            if (shop.Count(SalvoItem.Digout) == 0) shop.Buy(SalvoItem.Digout);
            while (shop.Count(SalvoItem.RepairKit) < 2 && shop.Buy(SalvoItem.RepairKit)) { }
        }
    }
}
