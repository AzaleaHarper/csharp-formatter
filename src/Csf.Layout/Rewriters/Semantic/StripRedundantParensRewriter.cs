using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes parentheses that are <em>provably</em> redundant — parens whose removal
/// cannot change precedence, associativity, or the meaning of the surrounding
/// expression (spec § 4.9, § 4.12). Examples: <c>return (x);</c>, <c>((a + b))</c>,
/// a paren wrapping a single primary expression.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: removing a load-bearing paren silently changes evaluation.
/// This rewriter is deliberately conservative — it strips a
/// <see cref="ParenthesizedExpressionSyntax"/> only when one of three provably-safe
/// conditions holds, and KEEPS the paren in every other case:
/// </para>
/// <list type="number">
///   <item>
///     The inner expression is a <em>primary</em> expression (identifier, literal,
///     member access, invocation, …). A primary expression binds tighter than any
///     operator, so a paren around it never disambiguates anything.
///   </item>
///   <item>
///     The parent is a "no surrounding operator" context — an expression statement,
///     a <c>return</c>/<c>throw</c>/<c>yield</c>, an argument, or an initializer.
///     There is no operator competing for the inner expression, so the paren is pure
///     noise. (An assignment or conditional inner expression is still safe here:
///     nothing binds to it.)
///   </item>
///   <item>
///     The parent is a binary operator and the inner expression is a binary operator
///     of <em>strictly higher</em> precedence — e.g. <c>a + (b * c)</c>. The tighter
///     operator would bind first regardless, so the paren changes nothing.
///   </item>
/// </list>
/// <para>
/// Everything else keeps its parens: equal-precedence binary operators (associativity
/// could shift), a lower-precedence inner expression (the paren is load-bearing), a
/// conditional or assignment nested inside a larger operator expression, and any
/// shape this rewriter cannot prove safe. When in doubt, the paren stays.
/// </para>
/// <para>
/// The <see cref="SemanticModel"/> is held for parity with the other § 4.12 semantic
/// rewriters and to leave room for type-identity confirmation; the current
/// precedence reasoning is purely syntactic and already sound on its own.
/// </para>
/// </remarks>
public sealed class StripRedundantParensRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public StripRedundantParensRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    /// <summary>
    /// Relative binding strength of a binary operator; a higher number binds tighter.
    /// Mirrors the C# precedence table for binary operators (multiplicative is the
    /// tightest binary level). Returns 0 for any non-binary kind — an unknown kind is
    /// treated as the loosest, so it never qualifies as "strictly higher".
    /// </summary>
    private static int BinaryPrecedence(
        SyntaxKind syntaxKind)
        => syntaxKind switch
        {
            SyntaxKind.MultiplyExpression
                or SyntaxKind.DivideExpression
                or SyntaxKind.ModuloExpression => 10,
            SyntaxKind.AddExpression
                or SyntaxKind.SubtractExpression => 9,
            SyntaxKind.LeftShiftExpression
                or SyntaxKind.RightShiftExpression
                or SyntaxKind.UnsignedRightShiftExpression => 8,
            SyntaxKind.LessThanExpression
                or SyntaxKind.LessThanOrEqualExpression
                or SyntaxKind.GreaterThanExpression
                or SyntaxKind.GreaterThanOrEqualExpression => 7,
            SyntaxKind.EqualsExpression
                or SyntaxKind.NotEqualsExpression => 6,
            SyntaxKind.BitwiseAndExpression => 5,
            SyntaxKind.ExclusiveOrExpression => 4,
            SyntaxKind.BitwiseOrExpression => 3,
            SyntaxKind.LogicalAndExpression => 2,
            SyntaxKind.LogicalOrExpression => 1,
            _ => 0,
        };

    /// <summary>
    /// A comment just inside the parens would be lost if the parens were dropped: one on
    /// a paren itself (<c>(/* note */ x)</c>), and one on the inner expression's first or
    /// last token (<c>(Name(x) // note</c> with the <c>)</c> on the next line, or a
    /// comment line above the expression), whose trivia <see cref="Unwrap"/> replaces
    /// with the parens' own. Keep the parens so no comment disappears.
    /// </summary>
    private static bool HasCommentInsideTheParens(
        ParenthesizedExpressionSyntax parenthesizedExpression)
        => parenthesizedExpression
            .OpenParenToken
            .TrailingTrivia
            .Any(
                IsComment)
            || parenthesizedExpression
                .Expression
                .GetLeadingTrivia()
                .Any(
                    IsComment)
            || parenthesizedExpression
                .Expression
                .GetTrailingTrivia()
                .Any(
                    IsComment)
            || parenthesizedExpression
                .CloseParenToken
                .LeadingTrivia
                .Any(
                    IsComment);

    /// <summary>
    /// True when the parent is a binary operator and the inner expression is a binary
    /// operator of strictly higher precedence (so it would bind first without the
    /// parens). Equal precedence is rejected — associativity could shift evaluation.
    /// </summary>
    private static bool InnerOutbindsParentOperator(
        ExpressionSyntax inner,
        ParenthesizedExpressionSyntax parenthesizedExpression)
    {
        if (parenthesizedExpression
                .Parent is not BinaryExpressionSyntax parentBinary)
        {
            return false;
        }

        if (inner is not BinaryExpressionSyntax innerBinary)
        {
            return false;
        }

        var innerPrecedence
            = BinaryPrecedence(
                innerBinary.Kind());

        var parentPrecedence
            = BinaryPrecedence(
                parentBinary.Kind());

        return innerPrecedence > parentPrecedence;
    }

    private static bool IsComment(
        SyntaxTrivia syntaxTrivia)
        => syntaxTrivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || syntaxTrivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia);

    /// <summary>
    /// A primary expression binds tighter than every operator, so a paren around it is
    /// always redundant. A nested <see cref="ParenthesizedExpressionSyntax"/> counts —
    /// that is how <c>((x))</c> collapses one layer per visit.
    /// </summary>
    private static bool IsPrimaryExpression(
        ExpressionSyntax expression)
        => expression is IdentifierNameSyntax
            or LiteralExpressionSyntax
            or ParenthesizedExpressionSyntax
            or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax
            or MemberAccessExpressionSyntax
            or ConditionalAccessExpressionSyntax
            or ThisExpressionSyntax
            or BaseExpressionSyntax
            or PredefinedTypeSyntax
            or TupleExpressionSyntax;

    /// <param name="original">
    /// The pre-rewrite node; only its <see cref="SyntaxNode.Parent"/> is read. A node
    /// returned from <c>base.Visit</c> with collapsed children is detached, so the
    /// rewritten node carries no parent — the original must supply the parent context.
    /// </param>
    /// <param name="rewritten">
    /// The post-rewrite node; its <see cref="ParenthesizedExpressionSyntax.Expression"/>
    /// reflects any inner parens already stripped this pass, so precedence and
    /// primary-expression checks read it.
    /// </param>
    private static bool ParensAreRedundant(
        ParenthesizedExpressionSyntax original,
        ParenthesizedExpressionSyntax rewritten)
    {
        if (HasCommentInsideTheParens(rewritten))
        {
            return false;
        }

        var expressionSyntax
            = rewritten
                .Expression;

        if (IsPrimaryExpression(expressionSyntax))
        {
            return true;
        }

        if (ParentIsNoOperatorContext(original))
        {
            return true;
        }

        return InnerOutbindsParentOperator(
            expressionSyntax,
            original);
    }

    /// <summary>
    /// True when the parent has no operator competing for the inner expression — the
    /// paren is pure noise. A parenthesized parent counts: <c>((x))</c> has a redundant
    /// outer layer regardless of what <c>x</c> is. Excludes contexts where a paren is
    /// grammatically required (e.g. an <c>if</c> condition supplies its own parens, so
    /// this node would not be a <see cref="ParenthesizedExpressionSyntax"/> child there
    /// anyway).
    /// </summary>
    private static bool ParentIsNoOperatorContext(
        ParenthesizedExpressionSyntax parenthesizedExpression)
        => parenthesizedExpression
            .Parent is ParenthesizedExpressionSyntax
                or ExpressionStatementSyntax
                or ReturnStatementSyntax
                or ThrowStatementSyntax
                or ThrowExpressionSyntax
                or YieldStatementSyntax
                or ArgumentSyntax
                or AttributeArgumentSyntax
                or EqualsValueClauseSyntax
                or ArrowExpressionClauseSyntax;

    /// <summary>
    /// Replaces the parenthesized node with its inner expression, preserving the outer
    /// leading and trailing trivia so spacing around the (former) parens survives.
    /// </summary>
    private static ExpressionSyntax Unwrap(
        ParenthesizedExpressionSyntax parenthesizedExpression)
    {
        var leadingTrivia
            = parenthesizedExpression
                .GetLeadingTrivia();

        var trailingTrivia
            = parenthesizedExpression
                .GetTrailingTrivia();

        return parenthesizedExpression
            .Expression
            .WithLeadingTrivia(
                leadingTrivia)
            .WithTrailingTrivia(
                trailingTrivia);
    }

    public override SyntaxNode? VisitParenthesizedExpression(
        ParenthesizedExpressionSyntax node)
    {
        var parenthesizedExpressionSyntax
            = (ParenthesizedExpressionSyntax)base
                .VisitParenthesizedExpression(
                    node)!;

        if (!ParensAreRedundant(
            node,
            parenthesizedExpressionSyntax))
        {
            return parenthesizedExpressionSyntax;
        }

        return Unwrap(
            parenthesizedExpressionSyntax);
    }
}
