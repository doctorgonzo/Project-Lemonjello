using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Coachbots.Coach
{
    /// <summary>
    /// Decides what bot code may touch. Bots get the Coachbots API, math, strings and collections.
    /// No files, network, threads, reflection, clocks, randomness or unsafe code: a bot can only
    /// read its sensors and set its controls, and the same match always plays out the same way.
    /// </summary>
    public static class SandboxRules
    {
        /// <summary>Namespaces whose every type is allowed.</summary>
        private static readonly string[] AllowedNamespaces = { "Coachbots.Api" };

        /// <summary>Allowed types, by metadata name. Nested types of these are allowed too.</summary>
        private static readonly HashSet<string> AllowedTypes = new HashSet<string>
        {
            "System.Object", "System.String", "System.Math", "System.MathF",
            "System.Boolean", "System.Char", "System.Byte", "System.SByte", "System.Int16", "System.UInt16",
            "System.Int32", "System.UInt32", "System.Int64", "System.UInt64", "System.Single", "System.Double", "System.Decimal",
            "System.Void", "System.Enum", "System.ValueType", "System.Array", "System.Nullable", "System.Nullable`1",
            "System.ValueTuple", "System.ValueTuple`1", "System.ValueTuple`2", "System.ValueTuple`3", "System.ValueTuple`4",
            "System.ValueTuple`5", "System.ValueTuple`6", "System.ValueTuple`7", "System.ValueTuple`8",
            "System.Tuple", "System.Tuple`1", "System.Tuple`2", "System.Tuple`3", "System.Tuple`4",
            "System.Func`1", "System.Func`2", "System.Func`3", "System.Func`4", "System.Func`5", "System.Func`6",
            "System.Action", "System.Action`1", "System.Action`2", "System.Action`3", "System.Action`4", "System.Action`5",
            "System.Predicate`1", "System.Comparison`1",
            "System.IComparable", "System.IComparable`1", "System.IEquatable`1", "System.IDisposable", "System.IFormattable",
            "System.Exception", "System.InvalidOperationException", "System.ArgumentException",
            "System.ArgumentOutOfRangeException", "System.ArgumentNullException", "System.NotImplementedException",
            "System.NotSupportedException", "System.IndexOutOfRangeException", "System.ObsoleteAttribute",
            "System.MidpointRounding", "System.StringComparison", "System.StringSplitOptions",
            "System.Collections.IEnumerable", "System.Collections.IEnumerator",
            "System.Collections.Generic.List`1", "System.Collections.Generic.Dictionary`2", "System.Collections.Generic.HashSet`1",
            "System.Collections.Generic.Queue`1", "System.Collections.Generic.Stack`1", "System.Collections.Generic.LinkedList`1",
            "System.Collections.Generic.LinkedListNode`1", "System.Collections.Generic.SortedDictionary`2",
            "System.Collections.Generic.SortedList`2", "System.Collections.Generic.SortedSet`1",
            "System.Collections.Generic.KeyValuePair`2", "System.Collections.Generic.KeyValuePair",
            "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.IEnumerator`1",
            "System.Collections.Generic.ICollection`1", "System.Collections.Generic.IList`1", "System.Collections.Generic.ISet`1",
            "System.Collections.Generic.IReadOnlyCollection`1", "System.Collections.Generic.IReadOnlyList`1",
            "System.Collections.Generic.IDictionary`2", "System.Collections.Generic.IReadOnlyDictionary`2",
            "System.Collections.Generic.Comparer`1", "System.Collections.Generic.EqualityComparer`1",
            "System.Collections.Generic.IComparer`1", "System.Collections.Generic.IEqualityComparer`1",
            "System.Collections.Generic.KeyNotFoundException",
            "System.Linq.Enumerable", "System.Linq.IOrderedEnumerable`1", "System.Linq.IGrouping`2", "System.Linq.ILookup`2",
            "System.Text.StringBuilder",
        };

        /// <summary>Members that are off limits even on allowed types.</summary>
        private static readonly HashSet<string> BannedMembers = new HashSet<string>
        {
            "System.Object.GetType",          // the way into reflection
            "System.Linq.Enumerable.Range",   // can spin for billions of steps inside the runtime, out of reach of the budget
            "System.Linq.Enumerable.Repeat",
        };

        /// <summary>Preprocessor lines that can't change what the code does. Every other one (#if, #define, #line...) is refused.</summary>
        private static readonly HashSet<SyntaxKind> HarmlessDirectives = new HashSet<SyntaxKind>
        {
            SyntaxKind.RegionDirectiveTrivia, SyntaxKind.EndRegionDirectiveTrivia, SyntaxKind.NullableDirectiveTrivia,
            SyntaxKind.PragmaWarningDirectiveTrivia,
        };

        private const string DirectiveMessage =
            "Preprocessor lines like #if and #define aren't allowed in bot code (only #region, #nullable and #pragma warning are).";

        /// <summary>Checks a parsed, compiled bot. Returns one message per violation (empty when clean).</summary>
        public static List<Diagnostic> Check(CSharpCompilation compilation, SyntaxTree tree)
        {
            var problems = new List<Diagnostic>();
            SemanticModel model = compilation.GetSemanticModel(tree);
            IAssemblySymbol self = compilation.Assembly;

            void FailAt(Location where, string message)
            {
                problems.Add(Diagnostic.Create(new DiagnosticDescriptor("SANDBOX", "Not allowed in bot code", "{0}", "Sandbox",
                    DiagnosticSeverity.Error, true), where, message));
            }
            void Fail(SyntaxNode node, string message) => FailAt(node.GetLocation(), message);

            // ---- preprocessor lines: a switched-off #if branch is text none of the checks below ever look at, so
            //      conditional compilation is refused outright. Lines that can't change what the code does are fine.
            foreach (SyntaxTrivia t in tree.GetRoot().DescendantTrivia(descendIntoTrivia: true))
            {
                if (t.IsKind(SyntaxKind.DisabledTextTrivia)) { FailAt(t.GetLocation(), DirectiveMessage); continue; }
                if (t.IsDirective && !HarmlessDirectives.Contains(t.Kind())) FailAt(t.GetLocation(), DirectiveMessage);
            }

            foreach (SyntaxNode node in tree.GetRoot().DescendantNodesAndSelf())
            {
                // ---- syntax that is never allowed
                switch (node)
                {
                    case AttributeListSyntax _: Fail(node, "Attributes aren't allowed in bot code."); continue;
                    case UnsafeStatementSyntax _:
                    case PointerTypeSyntax _:
                    case FunctionPointerTypeSyntax _:
                    case FixedStatementSyntax _:
                    case StackAllocArrayCreationExpressionSyntax _:
                    case ImplicitStackAllocArrayCreationExpressionSyntax _:
                        Fail(node, "Unsafe code, pointers and stackalloc aren't allowed."); continue;
                    case GotoStatementSyntax _: Fail(node, "goto isn't allowed; use a loop."); continue;
                    case LockStatementSyntax _: Fail(node, "lock isn't allowed; bots run on one thread."); continue;
                    case DestructorDeclarationSyntax _: Fail(node, "Finalizers aren't allowed."); continue;
                    case TypeOfExpressionSyntax _: Fail(node, "typeof isn't allowed (no reflection)."); continue;
                    case AwaitExpressionSyntax _: Fail(node, "async/await isn't allowed."); continue;
                    case MakeRefExpressionSyntax _:
                    case RefTypeExpressionSyntax _:
                    case RefValueExpressionSyntax _:
                        Fail(node, "This keyword isn't allowed."); continue;
                }

                if (node.IsKind(SyntaxKind.ArgListExpression)) { Fail(node, "__arglist isn't allowed."); continue; }

                if (node is MemberDeclarationSyntax member)
                {
                    SyntaxTokenList mods = member.Modifiers;
                    if (mods.Any(SyntaxKind.UnsafeKeyword)) Fail(node, "unsafe isn't allowed.");
                    if (mods.Any(SyntaxKind.ExternKeyword)) Fail(node, "extern isn't allowed.");
                    if (mods.Any(SyntaxKind.AsyncKeyword)) Fail(node, "async isn't allowed.");
                    if (mods.Any(SyntaxKind.StaticKeyword))
                    {
                        if (node is FieldDeclarationSyntax f && !f.Modifiers.Any(SyntaxKind.ConstKeyword))
                            Fail(node, "Static fields aren't allowed (state must live in your bot instance). Use const, or an instance field.");
                        if (node is PropertyDeclarationSyntax p && p.AccessorList != null && p.AccessorList.Accessors.Any(a => a.Body == null && a.ExpressionBody == null))
                            Fail(node, "Static auto-properties aren't allowed (they hide a static field).");
                        if (node is EventFieldDeclarationSyntax) Fail(node, "Static events aren't allowed.");
                        if (node is ConstructorDeclarationSyntax) Fail(node, "Static constructors aren't allowed.");
                    }
                }
                if (node is LocalFunctionStatementSyntax lf && lf.Modifiers.Any(SyntaxKind.AsyncKeyword)) Fail(node, "async isn't allowed.");
                if (node is AnonymousFunctionExpressionSyntax fn && fn.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword)) Fail(node, "async isn't allowed.");

                // ---- everything a name, call or expression refers to must be on the allow list
                if (node is ExpressionSyntax || node is TypeSyntax || node is ConstructorInitializerSyntax ||
                    node is CommonForEachStatementSyntax || node is PrimaryConstructorBaseTypeSyntax)
                {
                    SymbolInfo info = model.GetSymbolInfo(node);
                    if (info.Symbol != null && !SymbolAllowed(info.Symbol, self, out string why)) { Fail(node, why); continue; }

                    if (node is ExpressionSyntax)
                    {
                        TypeInfo ti = model.GetTypeInfo(node);
                        if (ti.Type != null && !TypeAllowed(ti.Type, self, out string why2)) { Fail(node, why2); continue; }
                        if (ti.ConvertedType != null && !TypeAllowed(ti.ConvertedType, self, out string why3)) { Fail(node, why3); continue; }
                    }
                }
                if (node is CommonForEachStatementSyntax fe)
                {
                    ForEachStatementInfo fi = model.GetForEachStatementInfo(fe);
                    if (fi.GetEnumeratorMethod != null && !SymbolAllowed(fi.GetEnumeratorMethod, self, out string why)) Fail(node, why);
                }
            }

            // Deduplicate: one node can fail as both a symbol and a type.
            return problems.GroupBy(d => (d.Location.SourceSpan.Start, d.GetMessage())).Select(g => g.First()).ToList();
        }

        private static bool SymbolAllowed(ISymbol s, IAssemblySymbol self, out string why)
        {
            why = null;
            switch (s)
            {
                case INamespaceSymbol _:
                case ILocalSymbol _:
                case IParameterSymbol _:
                case ILabelSymbol _:
                case IRangeVariableSymbol _:
                case IDiscardSymbol _:
                case IAliasSymbol _:
                    return true;
                case ITypeSymbol t:
                    return TypeAllowed(t, self, out why);
                case IMethodSymbol m:
                    m = m.ReducedFrom ?? m;
                    if (m.MethodKind == MethodKind.LambdaMethod || m.MethodKind == MethodKind.LocalFunction ||
                        m.MethodKind == MethodKind.AnonymousFunction) return true;
                    foreach (ITypeSymbol ta in m.TypeArguments) if (!TypeAllowed(ta, self, out why)) return false;
                    break;
            }

            if (s.ContainingAssembly != null && SymbolEqualityComparer.Default.Equals(s.ContainingAssembly, self)) return true;
            INamedTypeSymbol owner = s.ContainingType;
            if (owner == null) return true;
            if (!TypeAllowed(owner, self, out why)) return false;
            string full = FullName(owner.OriginalDefinition) + "." + s.Name;
            if (BannedMembers.Contains(full)) { why = $"'{owner.Name}.{s.Name}' isn't allowed in bot code."; return false; }
            return true;
        }

        private static bool TypeAllowed(ITypeSymbol t, IAssemblySymbol self, out string why)
        {
            why = null;
            switch (t)
            {
                case IArrayTypeSymbol a: return TypeAllowed(a.ElementType, self, out why);
                case IPointerTypeSymbol _:
                case IFunctionPointerTypeSymbol _:
                    why = "Pointers aren't allowed."; return false;
                case IDynamicTypeSymbol _: why = "dynamic isn't allowed."; return false;
                case ITypeParameterSymbol _: return true;
                case IErrorTypeSymbol _: return true; // the compiler reports these itself
            }
            if (!(t is INamedTypeSymbol n)) return true;
            if (n.IsAnonymousType) return true;
            if (n.ContainingAssembly != null && SymbolEqualityComparer.Default.Equals(n.ContainingAssembly, self)) return true;
            if (n.IsTupleType)
            {
                foreach (IFieldSymbol e in n.TupleElements) if (!TypeAllowed(e.Type, self, out why)) return false;
                return true;
            }

            INamedTypeSymbol outer = n.OriginalDefinition;
            while (outer.ContainingType != null) outer = outer.ContainingType;
            string ns = outer.ContainingNamespace?.ToDisplayString() ?? "";
            bool ok = AllowedNamespaces.Any(a => ns == a || ns.StartsWith(a + ".", StringComparison.Ordinal)) || AllowedTypes.Contains(FullName(outer));
            if (!ok) { why = $"'{n.ToDisplayString()}' isn't available to bots. Bots can use the Coachbots.Api types, math, strings, StringBuilder, collections and LINQ."; return false; }
            foreach (ITypeSymbol ta in n.TypeArguments) if (!TypeAllowed(ta, self, out why)) return false;
            return true;
        }

        private static string FullName(INamedTypeSymbol t)
        {
            string ns = t.ContainingNamespace == null || t.ContainingNamespace.IsGlobalNamespace ? "" : t.ContainingNamespace.ToDisplayString() + ".";
            return ns + t.MetadataName;
        }
    }
}
