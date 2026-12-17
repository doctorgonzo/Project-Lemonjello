using System;
using System.Reflection;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>Thrown by a guarded gunner whose call ran past its operation budget.</summary>
    public sealed class SalvoBudgetExceededException : Exception
    {
        public SalvoBudgetExceededException(string reason) : base(reason) { }
    }

    /// <summary>
    /// A gunner assembly made by the sandbox compiler (BotCompiler with the ISalvoGunner interface), loaded and ready to
    /// create gunners from. The same budget class the arena uses is injected into it; this resets the budget before each
    /// call. SALVO's own copy of the arena's LoadedBot, because the two sims don't reference each other.
    /// </summary>
    public sealed class SalvoLoadedGunner
    {
        public const string BudgetTypeName = "__CoachbotsBudget";

        public long VolleyBudget = 2_000_000, StartBudget = 2_000_000, ShopBudget = 500_000;
        public string TypeName { get; }

        private readonly Type _type;
        private readonly Action<long> _begin;
        private readonly Func<bool> _exhausted;
        private readonly Func<string> _reason;

        private SalvoLoadedGunner(Type type, Action<long> begin, Func<bool> exhausted, Func<string> reason)
        {
            _type = type; _begin = begin; _exhausted = exhausted; _reason = reason; TypeName = type.FullName;
        }

        /// <summary>Takes the budgets from a SALVO config.</summary>
        public SalvoLoadedGunner WithBudgets(SalvoConfig cfg)
        {
            VolleyBudget = cfg.GunnerVolleyBudget; StartBudget = cfg.GunnerStartBudget; ShopBudget = cfg.GunnerShopBudget;
            return this;
        }

        /// <summary>A fresh gunner, wrapped in its budget guard.</summary>
        public ISalvoGunner Create() => new GuardedGunner((ISalvoGunner)Activator.CreateInstance(_type), this);

        public static SalvoLoadedGunner Load(byte[] assemblyBytes, string typeName) => FromAssembly(Assembly.Load(assemblyBytes), typeName);

        public static SalvoLoadedGunner FromAssembly(Assembly asm, string typeName)
        {
            if (asm == null) throw new ArgumentNullException(nameof(asm));
            Type t = asm.GetType(typeName, true);
            if (!typeof(ISalvoGunner).IsAssignableFrom(t)) throw new InvalidOperationException($"{typeName} is not an ISalvoGunner.");
            Type budget = asm.GetType(BudgetTypeName, true);
            MethodInfo begin = budget.GetMethod("Begin", BindingFlags.Public | BindingFlags.Static);
            MethodInfo exhausted = budget.GetMethod("IsExhausted", BindingFlags.Public | BindingFlags.Static);
            MethodInfo reason = budget.GetMethod("GetReason", BindingFlags.Public | BindingFlags.Static);
            if (begin == null || exhausted == null || reason == null)
                throw new InvalidOperationException("Not a sandbox-compiled gunner: the budget class is missing.");
            return new SalvoLoadedGunner(t,
                (Action<long>)begin.CreateDelegate(typeof(Action<long>)),
                (Func<bool>)exhausted.CreateDelegate(typeof(Func<bool>)),
                (Func<string>)reason.CreateDelegate(typeof(Func<string>)));
        }

        internal void Guard(long ops, Action call)
        {
            _begin(ops);
            try { call(); }
            catch (Exception) when (_exhausted()) { throw new SalvoBudgetExceededException(_reason()); }
        }

        private sealed class GuardedGunner : ISalvoGunner, ISalvoShopper
        {
            private readonly ISalvoGunner _inner;
            private readonly SalvoLoadedGunner _src;

            public GuardedGunner(ISalvoGunner inner, SalvoLoadedGunner src) { _inner = inner; _src = src; }

            public void OnRoundStart(SalvoRoundInfo info) => _src.Guard(_src.StartBudget, () => _inner.OnRoundStart(info));

            public SalvoOrder OnVolley(ISalvoView view)
            {
                SalvoOrder o = SalvoOrder.Skip;
                _src.Guard(_src.VolleyBudget, () => o = _inner.OnVolley(view));
                return o;
            }

            public void OnShop(ISalvoShop shop)
            {
                if (_inner is ISalvoShopper s) _src.Guard(_src.ShopBudget, () => s.OnShop(shop));
            }
        }
    }
}
