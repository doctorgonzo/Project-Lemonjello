using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Coachbots.Coach
{
    public sealed class CompileResult
    {
        public bool Success;
        /// <summary>The compiled bot assembly. Load it with Coachbots.Sim.LoadedBot.Load.</summary>
        public byte[] Assembly;
        /// <summary>Full name of the main class (the one implementing IBot, or the interface asked for).</summary>
        public string BotTypeName;
        /// <summary>Human-readable problems, "line N: message". Empty on success.</summary>
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// Compiles one file of bot source into a sandboxed assembly: checks it against the allow list,
    /// injects the operation budget, and emits a .NET Standard 2.1 library that Unity's Mono and
    /// modern .NET can both load.
    /// </summary>
    public static class BotCompiler
    {
        public const string BudgetTypeName = "__CoachbotsBudget";
        public const int MaxSourceChars = 120_000;

        private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.CSharp10);

        private static IReadOnlyList<MetadataReference> _references;

        private static IReadOnlyList<MetadataReference> References
        {
            get
            {
                if (_references != null) return _references;
                string dir = AppContext.BaseDirectory;
                string netstandard = Path.Combine(dir, "refs", "netstandard.dll");
                if (!File.Exists(netstandard)) throw new FileNotFoundException("Missing the .NET Standard 2.1 reference assembly.", netstandard);
                string api = typeof(Coachbots.Api.IBot).Assembly.Location;
                _references = new[] { MetadataReference.CreateFromFile(netstandard), MetadataReference.CreateFromFile(api) };
                return _references;
            }
        }

        /// <param name="mainInterface">The interface the one main class must implement: IBot for arena bots, ISalvoGunner for SALVO gunners.</param>
        public static CompileResult Compile(string source, string assemblyName = null, string mainInterface = "Coachbots.Api.IBot")
        {
            var result = new CompileResult();
            if (string.IsNullOrWhiteSpace(source)) { result.Errors.Add("The code is empty."); return result; }
            if (source.Length > MaxSourceChars) { result.Errors.Add($"The code is too long ({source.Length} characters, limit {MaxSourceChars})."); return result; }

            assemblyName ??= "CoachbotsBot_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, allowUnsafe: false, nullableContextOptions: NullableContextOptions.Disable,
                concurrentBuild: false, deterministic: true);

            // 1. Compile the code as written, to report its own errors and check it against the rules.
            SyntaxTree tree = CSharpSyntaxTree.ParseText(source, ParseOptions, path: "Bot.cs");
            SyntaxTree support = CSharpSyntaxTree.ParseText(SupportSource, ParseOptions, path: "Support.cs");
            CSharpCompilation checking = CSharpCompilation.Create(assemblyName, new[] { tree, support }, References, options);

            var errors = checking.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == tree).ToList();
            if (errors.Count == 0) errors.AddRange(SandboxRules.Check(checking, tree));
            if (errors.Count == 0)
            {
                string botProblem = FindBotType(checking, tree, mainInterface, out string botType);
                if (botProblem != null) result.Errors.Add(botProblem);
                result.BotTypeName = botType;
            }
            if (errors.Count > 0 || result.Errors.Count > 0)
            {
                result.Errors.InsertRange(0, errors.Take(25).Select(Describe));
                if (errors.Count > 25) result.Errors.Add($"... and {errors.Count - 25} more.");
                return result;
            }

            // 2. Inject the budget and emit.
            SemanticModel model = checking.GetSemanticModel(tree);
            SyntaxNode guarded = new BudgetRewriter(model).Visit(tree.GetRoot());
            SyntaxTree guardedTree = CSharpSyntaxTree.Create((CSharpSyntaxNode)guarded, ParseOptions, "Bot.cs");
            SyntaxTree budget = CSharpSyntaxTree.ParseText(BudgetSource, ParseOptions, path: "Budget.cs");
            CSharpCompilation final = CSharpCompilation.Create(assemblyName, new[] { guardedTree, support, budget }, References, options);

            // 3. The code that will actually run goes through the same rules once more, so nothing the budget step
            //    changed (or got wrong) can reach the build without having been checked.
            List<Diagnostic> changed = SandboxRules.Check(final, guardedTree);
            if (changed.Count > 0)
            {
                result.Errors.Add("Internal error: the code failed the sandbox rules after the budget checks were added, so it was refused:");
                result.Errors.AddRange(changed.Take(10).Select(Describe));
                return result;
            }

            using var ms = new MemoryStream();
            var emit = final.Emit(ms);
            if (!emit.Success)
            {
                // Shouldn't happen once the original compiled; report it as an internal problem.
                result.Errors.Add("Internal error while adding the budget checks:");
                result.Errors.AddRange(emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10).Select(d => d.ToString()));
                return result;
            }
            result.Assembly = ms.ToArray();
            result.Success = true;
            return result;
        }

        private static string Describe(Diagnostic d)
        {
            var span = d.Location.GetLineSpan();
            return $"line {span.StartLinePosition.Line + 1}: {d.GetMessage()}";
        }

        private static string FindBotType(CSharpCompilation c, SyntaxTree tree, string mainInterface, out string typeName)
        {
            typeName = null;
            SemanticModel model = c.GetSemanticModel(tree);
            INamedTypeSymbol ibot = c.GetTypeByMetadataName(mainInterface);
            string iname = mainInterface.Substring(mainInterface.LastIndexOf('.') + 1);
            if (ibot == null) return $"Unknown interface {mainInterface}.";
            var bots = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Select(cd => model.GetDeclaredSymbol(cd))
                .Where(t => t != null && !t.IsAbstract && t.AllInterfaces.Contains(ibot, SymbolEqualityComparer.Default))
                .ToList();
            if (bots.Count == 0) return $"No class implements {mainInterface}. The file needs exactly one public, non-abstract bot class.";
            if (bots.Count > 1) return $"More than one class implements {iname} ({string.Join(", ", bots.Select(b => b.Name))}). Keep exactly one.";
            INamedTypeSymbol bot = bots[0];
            if (bot.DeclaredAccessibility != Accessibility.Public || (bot.ContainingType != null))
                return $"The bot class {bot.Name} must be public and not nested inside another class.";
            if (bot.IsGenericType) return $"The bot class {bot.Name} can't be generic.";
            if (!bot.InstanceConstructors.Any(k => k.Parameters.Length == 0 && k.DeclaredAccessibility == Accessibility.Public))
                return $"The bot class {bot.Name} needs a public constructor with no parameters.";
            typeName = bot.ToDisplayString(new SymbolDisplayFormat(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces));
            return null;
        }

        /// <summary>Compiler support types that .NET Standard 2.1 lacks (so records and init work).</summary>
        private const string SupportSource = @"
namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }";

        /// <summary>
        /// The budget every bot pays into. Static, but each bot assembly gets its own copy, and the
        /// host resets it before every call, so robots never share it. Limits: operations per call
        /// (deterministic), call depth, and two safety nets that only trip on runaway code: memory
        /// growth during one call, and 250 ms of wall-clock time.
        /// </summary>
        private const string BudgetSource = @"
public static class " + BudgetTypeName + @"
{
    private const int MaxDepth = 256;
    private const long MaxMemoryGrowth = 64L * 1024 * 1024;
    private const long MaxMilliseconds = 250;

    private static long _left;
    private static int _depth;
    private static bool _out;
    private static string _reason;
    private static int _counter;
    private static long _memoryAtStart;
    private static long _startTimestamp;

    public static void Begin(long operations)
    {
        _left = operations; _depth = 0; _out = false; _reason = null; _counter = 0;
        _memoryAtStart = System.GC.GetTotalMemory(false);
        _startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public static bool IsExhausted() => _out;
    public static string GetReason() => _reason ?? ""operation budget"";

    public static void Tick()
    {
        if (_out || --_left < 0) Fail(""ran out of operations"");
        if ((++_counter & 63) == 0) SafetyNets();
    }

    public static void Enter()
    {
        if (++_depth > MaxDepth) Fail(""calls nested too deep (runaway recursion?)"");
        Tick();
    }

    public static void Exit() { _depth--; }

    public static void Rethrow() { if (_out) Fail(_reason); }

    public static int Alloc(int n) { Charge(n); return n; }
    public static long Alloc(long n) { Charge(n); return n; }
    public static uint Alloc(uint n) { Charge(n); return n; }
    public static ulong Alloc(ulong n) { Charge(n > long.MaxValue ? long.MaxValue : (long)n); return n; }

    private static void Charge(long n)
    {
        if (_out) Fail(_reason);
        if (n > 0) { _left -= n; if (_left < 0) Fail(""allocated too much""); }
        SafetyNets();
    }

    private static void SafetyNets()
    {
        if (System.GC.GetTotalMemory(false) - _memoryAtStart > MaxMemoryGrowth) Fail(""used too much memory"");
        long elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - _startTimestamp) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        if (elapsed > MaxMilliseconds) Fail(""took too long"");
    }

    private static void Fail(string why)
    {
        if (!_out) { _out = true; _reason = why; }
        throw new System.OperationCanceledException(""Coachbots budget: "" + _reason);
    }
}";
    }
}
