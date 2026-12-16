using System;
using System.Reflection;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>Thrown by a guarded bot whose call ran past its operation budget. The tick's thinking is skipped.</summary>
    public sealed class BotBudgetExceededException : Exception
    {
        public BotBudgetExceededException(string reason) : base(reason) { }
    }

    /// <summary>
    /// Runs a sandbox-compiled bot under its operation budget. The compiler injects a budget class
    /// into every bot assembly; this wrapper resets it before each call and turns an overrun into
    /// a <see cref="BotBudgetExceededException"/> the match can report.
    /// </summary>
    public sealed class GuardedBot : IBot, IChassisChoice
    {
        private readonly IBot _inner;
        private readonly LoadedBot _source;

        internal GuardedBot(IBot inner, LoadedBot source) { _inner = inner; _source = source; }

        /// <summary>Charges built-in service calls (navigation) to this bot's running budget.</summary>
        internal Action<long> Spend => _source.Spend;

        public void OnStart(BotInfo info) => Guard(_source.StartBudget, () => _inner.OnStart(info));

        public void OnTick(ISensors sensors, IControls controls) => Guard(_source.TickBudget, () => _inner.OnTick(sensors, controls));

        /// <summary>The wrapped bot's chassis, read under the start budget. Standard if it doesn't pick one.</summary>
        public ChassisType Chassis
        {
            get
            {
                if (!(_inner is IChassisChoice choice)) return ChassisType.Standard;
                ChassisType t = ChassisType.Standard;
                Guard(_source.StartBudget, () => t = choice.Chassis);
                return t;
            }
        }

        private void Guard(long ops, Action call)
        {
            _source.Begin(ops);
            try { call(); }
            catch (Exception) when (_source.Exhausted()) { throw new BotBudgetExceededException(_source.Reason()); }
        }
    }

    /// <summary>
    /// A bot assembly made by the sandbox compiler, loaded and ready to create robots from.
    /// Loading the same bytes twice gives two independent copies.
    /// </summary>
    public sealed class LoadedBot
    {
        /// <summary>Name of the budget class the sandbox compiler injects. Bot code can't reference it.</summary>
        public const string BudgetTypeName = "__CoachbotsBudget";

        /// <summary>Operations allowed per OnTick call (loop passes, method calls, array elements).</summary>
        public long TickBudget = 200_000;
        /// <summary>Operations allowed for OnStart.</summary>
        public long StartBudget = 2_000_000;

        public string TypeName { get; }

        private readonly Type _botType;
        private readonly Action<long> _begin;
        private readonly Func<bool> _exhausted;
        private readonly Func<string> _reason;
        private readonly Func<long, long> _alloc;

        private LoadedBot(Type botType, Action<long> begin, Func<bool> exhausted, Func<string> reason, Func<long, long> alloc)
        {
            _botType = botType; _begin = begin; _exhausted = exhausted; _reason = reason; _alloc = alloc;
            TypeName = botType.FullName;
        }

        internal void Begin(long ops) => _begin(ops);
        internal bool Exhausted() => _exhausted();
        internal string Reason() => _reason();
        /// <summary>Takes operations from the running call's budget; throws (as bot code would) when it runs out.</summary>
        internal void Spend(long ops) => _alloc(ops);

        /// <summary>Creates a fresh robot brain, wrapped in its budget guard.</summary>
        public IBot Create() => new GuardedBot((IBot)Activator.CreateInstance(_botType), this);

        /// <summary>Loads a sandbox-compiled bot assembly. Throws if it isn't one.</summary>
        public static LoadedBot Load(byte[] assemblyBytes, string botTypeName) => FromAssembly(Assembly.Load(assemblyBytes), botTypeName);

        /// <summary>
        /// Wraps a sandbox-compiled bot assembly the caller loaded itself (the game server loads each match's bots into a
        /// context it can unload afterwards). Throws if it isn't one.
        /// </summary>
        public static LoadedBot FromAssembly(Assembly asm, string botTypeName)
        {
            if (asm == null) throw new ArgumentNullException(nameof(asm));
            Type botType = asm.GetType(botTypeName, true);
            if (!typeof(IBot).IsAssignableFrom(botType)) throw new InvalidOperationException($"{botTypeName} is not an IBot.");
            Type budget = asm.GetType(BudgetTypeName, true);
            MethodInfo begin = budget.GetMethod("Begin", BindingFlags.Public | BindingFlags.Static);
            MethodInfo exhausted = budget.GetMethod("IsExhausted", BindingFlags.Public | BindingFlags.Static);
            MethodInfo reason = budget.GetMethod("GetReason", BindingFlags.Public | BindingFlags.Static);
            MethodInfo alloc = budget.GetMethod("Alloc", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(long) }, null);
            if (begin == null || exhausted == null || reason == null || alloc == null)
                throw new InvalidOperationException("Not a sandbox-compiled bot: the budget class is missing.");
            return new LoadedBot(botType,
                (Action<long>)begin.CreateDelegate(typeof(Action<long>)),
                (Func<bool>)exhausted.CreateDelegate(typeof(Func<bool>)),
                (Func<string>)reason.CreateDelegate(typeof(Func<string>)),
                (Func<long, long>)alloc.CreateDelegate(typeof(Func<long, long>)));
        }
    }
}
