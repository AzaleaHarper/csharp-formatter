using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Applies the guard-clause / invert-<c>if</c> transformation (spec § 4.12,
/// house rule 5): an <c>if</c> whose block body is the entire remainder of a
/// <c>void</c>-returning method or local function becomes
/// <c>if (!cond) { return; }</c> followed by the body statements lifted into the
/// enclosing block — the happy path then sits at minimal indentation.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARDS — the rewrite preserves behaviour only under all of:
/// </para>
/// <list type="bullet">
///   <item>The <c>if</c> has no <c>else</c> clause.</item>
///   <item>Its body is a <see cref="BlockSyntax"/>.</item>
///   <item>It is the <em>last</em> statement of its enclosing block, and that block
///     is the body of a method or local function (so nothing follows it that the
///     inserted <c>return;</c> would skip).</item>
///   <item>That method / local function returns <c>void</c> — only then is a bare
///     <c>return;</c> legal and equivalent to "do nothing more".</item>
///   <item>The condition is side-effect-free: no invocation, assignment,
///     increment/decrement, <c>await</c>, or object creation. A side-effecting
///     condition runs once today; after inversion it still runs once, but negating
///     it must not be relied upon to change observable state — and a condition that
///     mutates state would make the inverted guard's early <c>return;</c> reorder
///     nothing yet still risks surprising the reader, so we conservatively skip it.</item>
/// </list>
/// <para>
/// The condition is negated with a single logical-not over a parenthesized copy
/// (<c>!(cond)</c>) — never via De Morgan, which is not always the desired shape.
/// <see cref="StripRedundantParensRewriter"/>, which runs later in the semantic
/// pipeline, removes the parentheses when they are redundant.
/// </para>
/// </remarks>
public sealed class InvertIfRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public InvertIfRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    private static IfStatementSyntax BuildGuard(
        IfStatementSyntax trailingIf)
    {
        // Negate the condition by wrapping the ORIGINAL condition node — its tokens
        // already carry the trivia the parser produced, so the layout engine spaces
        // them correctly. NormalizeWhitespace is deliberately NOT used: it mis-spaces
        // relational/`is` patterns (`is >` -> `is>`, a Roslyn normalizer bug).
        // The trailing block (`{ return; }`) is parsed from text so its braces get
        // canonical trivia; the layout engine re-renders block layout anyway.
        ExpressionSyntax expressionSyntax
            = Negate(
                trailingIf
                    .Condition);

        var ifStatementSyntax
            = (IfStatementSyntax)ParseStatement(
                """if (x) { return; }""");

        return ifStatementSyntax
            .WithCondition(
                expressionSyntax)
            .WithLeadingTrivia(
                trailingIf
                    .GetLeadingTrivia());
    }

    /// <summary>
    /// Negates a condition with a single logical-not. The operand is wrapped in
    /// parentheses unless it is already an atomic primary expression that binds
    /// tighter than the unary <c>!</c> — preventing both incorrect precedence
    /// (e.g. <c>!a &amp;&amp; b</c>) and redundant parentheses on a bare identifier.
    /// Parentheses are never elided via De Morgan, which is not always the desired
    /// shape. The original condition node is reused unchanged inside the wrapper so
    /// its tokens keep parser-supplied trivia.
    /// </summary>
    private static PrefixUnaryExpressionSyntax Negate(
        ExpressionSyntax condition)
    {
        var bareCondition
            = condition
                .WithoutTrivia();

        var operand
            = NeedsParenthesesUnderNot(
                condition)
                ? ParenthesizedExpression(
                    bareCondition)
                : bareCondition;

        return PrefixUnaryExpression(
            SyntaxKind.LogicalNotExpression,
            operand);
    }

    private static bool NeedsParenthesesUnderNot(
        ExpressionSyntax condition)
        => condition is not (IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax or LiteralExpressionSyntax or ParenthesizedExpressionSyntax or ThisExpressionSyntax or PrefixUnaryExpressionSyntax);

    private static bool ConditionHasSideEffects(
        ExpressionSyntax condition)
        => condition
            .DescendantNodesAndSelf()
            .Any(
                IsSideEffectingNode);

    private static IEnumerable<string> DeclaredLocalNames(
        SyntaxNode node)
        => node
            .DescendantNodesAndSelf()
            .SelectMany(
                LocalNamesOf);

    /// <summary>
    /// The <c>if</c> body must be a non-empty block. An empty-body <c>if</c> has no
    /// "function remainder" to de-nest — inverting it would just produce a guard
    /// with nothing after it, a pointless churn — so it is left alone.
    /// </summary>
    private static bool HasNonEmptyBlockBody(
        IfStatementSyntax ifStatement)
        => ifStatement.Statement is BlockSyntax { Statements.Count: > 0 };

    private static BlockSyntax Invert(
        BlockSyntax block)
    {
        var trailingIf
            = (IfStatementSyntax)block
                .Statements[^1];

        var blockSyntax
            = (BlockSyntax)trailingIf
                .Statement;

        var guard
            = BuildGuard(
                trailingIf);

        IEnumerable<StatementSyntax> liftedBody
            = blockSyntax
                .Statements;

        var rewrittenStatements
            = block
                .Statements
                .RemoveAt(
                    block.Statements.Count - 1)
                .Add(
                    guard)
                .AddRange(
                    liftedBody);

        return block
            .WithStatements(
                rewrittenStatements);
    }

    private static bool IsInvertibleIf(
        IfStatementSyntax ifStatement)
        => ifStatement
            .Else is null
            && HasNonEmptyBlockBody(
                ifStatement)
            && !ConditionHasSideEffects(
                ifStatement
                    .Condition);

    private bool IsInvertibleMethodBody(
        BlockSyntax originalBlock)
    {
        if (!IsMethodOrLocalFunctionBody(
            originalBlock))
        {
            return false;
        }

        if (TrailingIf(
                originalBlock) is not IfStatementSyntax trailingIf)
        {
            return false;
        }

        if (!IsInvertibleIf(
            trailingIf))
        {
            return false;
        }

        if (LiftingBodyCollidesWithEnclosingLocals(originalBlock, trailingIf))
        {
            return false;
        }

        return ReturnsVoid(
            originalBlock
                .Parent);
    }

    private static bool IsMethodOrLocalFunctionBody(
        BlockSyntax block)
        => block.Parent is MethodDeclarationSyntax or LocalFunctionStatementSyntax;

    private static IfStatementSyntax? TrailingIf(
        BlockSyntax block)
        => block.Statements.LastOrDefault() as IfStatementSyntax;

    // Lifting the if-body's statements into the enclosing method block puts the
    // locals they declare into that block's scope. If such a name is also declared
    // elsewhere in the block — a sibling statement or a nested block such as a
    // `foreach` — the lift makes the other declaration illegal (CS0128 in the same
    // scope, CS0136 in a nested one). Keep the `if` nested in that case.
    private static bool LiftingBodyCollidesWithEnclosingLocals(
        BlockSyntax methodBlock,
        IfStatementSyntax trailingIf)
    {
        var bodyLocalNames
            = DeclaredLocalNames(
                trailingIf
                    .Statement)
                .ToHashSet(
                    StringComparer.Ordinal);

        if (bodyLocalNames.Count == 0)
        {
            return false;
        }

        return methodBlock
            .Statements
            .Where(statement => statement != trailingIf)
            .SelectMany(
                DeclaredLocalNames)
            .Any(
                bodyLocalNames
                    .Contains);
    }

    private bool ReturnsVoid(
        SyntaxNode? methodOrLocalFunction)
    {
        if (methodOrLocalFunction is null)
        {
            return false;
        }

        var iSymbol
            = _model
                .GetDeclaredSymbol(
                    methodOrLocalFunction);

        return iSymbol is IMethodSymbol
        {
            ReturnsVoid: true
        };
    }

    private static bool IsMutatingPrefix(
        PrefixUnaryExpressionSyntax prefixUnary)
        => prefixUnary.IsKind(SyntaxKind.PreIncrementExpression) || prefixUnary.IsKind(SyntaxKind.PreDecrementExpression);

    private static bool IsSideEffectingNode(
        SyntaxNode node)
        => node is InvocationExpressionSyntax
        or ObjectCreationExpressionSyntax
        or AssignmentExpressionSyntax
        or AwaitExpressionSyntax
        or PostfixUnaryExpressionSyntax
            || node is PrefixUnaryExpressionSyntax prefixUnary && IsMutatingPrefix(prefixUnary);

    private static IEnumerable<string> LocalNamesOf(
        SyntaxNode node)
        => node switch
        {
            CatchDeclarationSyntax catchDeclaration when !catchDeclaration.Identifier.IsKind(SyntaxKind.None) => [
                catchDeclaration
                    .Identifier
                    .ValueText
            ],
            ForEachStatementSyntax forEach => [
                forEach
                    .Identifier
                    .ValueText
            ],
            LocalFunctionStatementSyntax localFunction => [
                localFunction
                    .Identifier
                    .ValueText
            ],
            SingleVariableDesignationSyntax designation => [
                designation
                    .Identifier
                    .ValueText
            ],
            VariableDeclaratorSyntax declarator => [
                declarator
                    .Identifier
                    .ValueText
            ],
            _ => [],
        };

    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        var blockSyntax
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        if (!IsInvertibleMethodBody(
            node))
        {
            return blockSyntax;
        }

        return Invert(
            blockSyntax);
    }
}
