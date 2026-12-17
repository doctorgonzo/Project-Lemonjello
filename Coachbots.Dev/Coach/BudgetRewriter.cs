using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Coachbots.Coach
{
    /// <summary>
    /// Rewrites checked bot code so it pays for what it does. Each loop pass costs one operation,
    /// each call enters a depth counter (so runaway recursion stops long before the stack overflows),
    /// each array element costs one operation, and catch blocks can't swallow the budget's own stop.
    /// The calls go to the budget class the compiler adds to every bot assembly.
    /// </summary>
    internal sealed class BudgetRewriter : CSharpSyntaxRewriter
    {
        private const string B = "global::" + BotCompiler.BudgetTypeName;
        private readonly SemanticModel _model;

        public BudgetRewriter(SemanticModel model) { _model = model; }

        private static StatementSyntax Call(string method) => ParseStatement($"{B}.{method}();");
        private static readonly StatementSyntax Tick = Call("Tick");

        // ------------------------------------------------------------- loops

        private static StatementSyntax Charged(StatementSyntax body) =>
            body is BlockSyntax b ? b.WithStatements(b.Statements.Insert(0, Tick)) : Block(Tick, body);

        public override SyntaxNode VisitWhileStatement(WhileStatementSyntax node)
        {
            var n = (WhileStatementSyntax)base.VisitWhileStatement(node);
            return n.WithStatement(Charged(n.Statement));
        }

        public override SyntaxNode VisitDoStatement(DoStatementSyntax node)
        {
            var n = (DoStatementSyntax)base.VisitDoStatement(node);
            return n.WithStatement(Charged(n.Statement));
        }

        public override SyntaxNode VisitForStatement(ForStatementSyntax node)
        {
            var n = (ForStatementSyntax)base.VisitForStatement(node);
            return n.WithStatement(Charged(n.Statement));
        }

        public override SyntaxNode VisitForEachStatement(ForEachStatementSyntax node)
        {
            var n = (ForEachStatementSyntax)base.VisitForEachStatement(node);
            return n.WithStatement(Charged(n.Statement));
        }

        public override SyntaxNode VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
        {
            var n = (ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node);
            return n.WithStatement(Charged(n.Statement));
        }

        // ------------------------------------------------------------- catch, arrays

        public override SyntaxNode VisitCatchClause(CatchClauseSyntax node)
        {
            var n = (CatchClauseSyntax)base.VisitCatchClause(node);
            return n.WithBlock(n.Block.WithStatements(n.Block.Statements.Insert(0, Call("Rethrow"))));
        }

        /// <summary>The budget's Alloc method, as a name to call. Parsed from our own fixed text, never the bot's.</summary>
        private static readonly ExpressionSyntax AllocMethod = ParseExpression($"{B}.Alloc");

        public override SyntaxNode VisitArrayRankSpecifier(ArrayRankSpecifierSyntax node)
        {
            var n = (ArrayRankSpecifierSyntax)base.VisitArrayRankSpecifier(node);
            if (!(node.Parent?.Parent is ArrayCreationExpressionSyntax)) return n;
            // Each size is wrapped as the node the checker saw. It must never be turned back into text and parsed again:
            // text can carry code the checker didn't see (a switched-off #if branch, for one).
            return n.WithSizes(SeparatedList(n.Sizes.Select(s => s is OmittedArraySizeExpressionSyntax ? s
                : InvocationExpression(AllocMethod, ArgumentList(SingletonSeparatedList(Argument(s.WithoutTrivia())))).WithTriviaFrom(s))));
        }

        // ------------------------------------------------------------- bodies: depth + tick

        public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            var n = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node);
            if (n.Body == null && n.ExpressionBody == null) return n;
            bool isVoid = node.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword);
            BlockSyntax body = Guard(n.Body, n.ExpressionBody, isVoid, IsIterator(node.Body));
            return n.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            var n = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node);
            if (n.Body == null && n.ExpressionBody == null) return n;
            bool isVoid = node.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword);
            BlockSyntax body = Guard(n.Body, n.ExpressionBody, isVoid, IsIterator(node.Body));
            return n.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
        {
            var n = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node);
            if (n.Body == null && n.ExpressionBody == null) return n;
            return n.WithBody(Guard(n.Body, n.ExpressionBody, true, false)).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitOperatorDeclaration(OperatorDeclarationSyntax node)
        {
            var n = (OperatorDeclarationSyntax)base.VisitOperatorDeclaration(node);
            if (n.Body == null && n.ExpressionBody == null) return n;
            return n.WithBody(Guard(n.Body, n.ExpressionBody, false, false)).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitConversionOperatorDeclaration(ConversionOperatorDeclarationSyntax node)
        {
            var n = (ConversionOperatorDeclarationSyntax)base.VisitConversionOperatorDeclaration(node);
            if (n.Body == null && n.ExpressionBody == null) return n;
            return n.WithBody(Guard(n.Body, n.ExpressionBody, false, false)).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitPropertyDeclaration(PropertyDeclarationSyntax node)
        {
            var n = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node);
            if (n.ExpressionBody == null) return n;
            // int X => expr;  becomes  int X { get { ...guarded... } }
            AccessorDeclarationSyntax get = AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, Guard(null, n.ExpressionBody, false, false));
            return n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(AccessorList(SingletonList(get)));
        }

        public override SyntaxNode VisitIndexerDeclaration(IndexerDeclarationSyntax node)
        {
            var n = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node);
            if (n.ExpressionBody == null) return n;
            AccessorDeclarationSyntax get = AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, Guard(null, n.ExpressionBody, false, false));
            return n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(AccessorList(SingletonList(get)));
        }

        public override SyntaxNode VisitAccessorDeclaration(AccessorDeclarationSyntax node)
        {
            var n = (AccessorDeclarationSyntax)base.VisitAccessorDeclaration(node);
            if (n.Body == null && n.ExpressionBody == null) return n; // auto-property
            bool isVoid = !node.IsKind(SyntaxKind.GetAccessorDeclaration);
            return n.WithBody(Guard(n.Body, n.ExpressionBody, isVoid, IsIterator(node.Body))).WithExpressionBody(null).WithSemicolonToken(default);
        }

        public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
        {
            bool isVoid = LambdaReturnsVoid(node);
            var n = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node);
            BlockSyntax body = Guard(n.Block, n.ExpressionBody == null ? null : ArrowExpressionClause(n.ExpressionBody), isVoid, IsIterator(node.Block));
            return n.WithExpressionBody(null).WithBlock(body);
        }

        public override SyntaxNode VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
        {
            bool isVoid = LambdaReturnsVoid(node);
            var n = (SimpleLambdaExpressionSyntax)base.VisitSimpleLambdaExpression(node);
            BlockSyntax body = Guard(n.Block, n.ExpressionBody == null ? null : ArrowExpressionClause(n.ExpressionBody), isVoid, IsIterator(node.Block));
            return n.WithExpressionBody(null).WithBlock(body);
        }

        public override SyntaxNode VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node)
        {
            var n = (AnonymousMethodExpressionSyntax)base.VisitAnonymousMethodExpression(node);
            return n.WithBlock(Guard(n.Block, null, true, false));
        }

        private bool LambdaReturnsVoid(AnonymousFunctionExpressionSyntax node) =>
            _model.GetSymbolInfo(node).Symbol is IMethodSymbol m && m.ReturnsVoid;

        /// <summary>
        /// { Enter(); try { body } finally { Exit(); } }. Iterators only get a tick, since their
        /// body runs in pieces and a depth counter would leak if the caller stopped early.
        /// </summary>
        private static BlockSyntax Guard(BlockSyntax block, ArrowExpressionClauseSyntax arrow, bool isVoid, bool iterator)
        {
            BlockSyntax inner = block ?? Block(
                arrow.Expression is ThrowExpressionSyntax t ? ThrowStatement(t.Expression)
                : isVoid ? (StatementSyntax)ExpressionStatement(arrow.Expression)
                : ReturnStatement(arrow.Expression));
            if (iterator) return inner.WithStatements(inner.Statements.Insert(0, Tick));
            return Block(
                Call("Enter"),
                TryStatement(inner, default, FinallyClause(Block(Call("Exit")))));
        }

        private static bool IsIterator(BlockSyntax body) =>
            body != null && body.DescendantNodes(n => !(n is AnonymousFunctionExpressionSyntax) && !(n is LocalFunctionStatementSyntax))
                .OfType<YieldStatementSyntax>().Any();
    }
}
