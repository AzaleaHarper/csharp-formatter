using System.Diagnostics.CodeAnalysis;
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
/// A null-conditional access is primary but its chain runs on: <c>a?.b.c</c> reads
/// <c>c</c> inside the chain, skipped with it when <c>a</c> is null, while the parens in
/// <c>(a?.b).c</c> end the chain, so <c>c</c> is read on the result, null included. So
/// parens around a null-conditional access stay wherever they are the receiver of an
/// operator the chain would take in: a member access, element access, call, postfix
/// <c>!</c>, <c>++</c> or <c>--</c>, or another <c>?.</c>. <c>(name?.Length).Equals(null)</c>
/// is <c>true</c> for a null name; <c>name?.Length.Equals(null)</c> is null.
/// </para>
/// <para>
/// PARSE GUARD: text without the parens can parse as something else. Unwrapped,
/// <c>F((a &lt; b), c &gt; (-d))</c> reads as a call of a generic <c>a&lt;b, c&gt;</c>, and
/// <c>((/*c*/f))(y)</c> as a cast of <c>(y)</c> to a type <c>f</c>; neither compiles. So each
/// member whose parens changed is parsed again from its own text, and unless that gives back
/// the tree the rewrite made, the member keeps all its parens. The whole file is checked the
/// same way last, for the parens outside a member (an attribute of a type, a base-type
/// argument, an enum value): a file that does not parse back keeps every paren.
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

    [return: NotNullIfNotNull(nameof(node))]
    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        var visitedNode
            = base
                .Visit(
                    node);

        if (node is null
            || visitedNode is null
            || ReferenceEquals(visitedNode, node)
            || !IsCheckedOnItsOwn(node))
        {
            return visitedNode;
        }

        return ParsesBackTheSame(
            node
                .SyntaxTree
                .Options,
            visitedNode)
            ? visitedNode
            : node;
    }

    // A member is parsed again on its own, and the whole file last; a type, a namespace and an
    // enum member are left to the file's check, as their text does not parse as a member alone.
    private static bool IsCheckedOnItsOwn(
        SyntaxNode node)
        => node is CompilationUnitSyntax
            or MemberDeclarationSyntax
                and not BaseTypeDeclarationSyntax
                and not BaseNamespaceDeclarationSyntax
                and not EnumMemberDeclarationSyntax;

    // Whether the rewritten node's text, parsed again, gives back the same tree (trivia aside).
    private static bool ParsesBackTheSame(
        ParseOptions parseOptions,
        SyntaxNode rewrittenNode)
    {
        var text
            = rewrittenNode
                .ToFullString();

        SyntaxNode? reparsedNode
            = rewrittenNode switch
            {
                CompilationUnitSyntax =>
                    SyntaxFactory
                        .ParseCompilationUnit(
                            text,
                            options: (CSharpParseOptions)parseOptions),
                GlobalStatementSyntax =>
                    SyntaxFactory
                        .ParseStatement(
                            text,
                            consumeFullText: true,
                            options: parseOptions),
                _ =>
                    SyntaxFactory
                        .ParseMemberDeclaration(
                            text,
                            consumeFullText: true,
                            options: parseOptions),
            };

        var expectedNode
            = rewrittenNode is GlobalStatementSyntax globalStatement
                ? globalStatement
                    .Statement
                : rewrittenNode;

        return reparsedNode is not null
            && HaveTheSameShape(
                expectedNode,
                reparsedNode);
    }

    // The same nodes and tokens, kind for kind and text for text, nested the same way. Trivia
    // aside, this is what a parse decides; an absent token held one way by a rewriter and
    // another by the parser (which IsEquivalentTo tells apart) is no difference here.
    private static bool HaveTheSameShape(
        SyntaxNodeOrToken expected,
        SyntaxNodeOrToken reparsed)
    {
        if (expected.RawKind != reparsed.RawKind)
        {
            return false;
        }

        if (expected.IsToken)
        {
            return expected.IsMissing == reparsed.IsMissing
                && expected.AsToken().Text == reparsed.AsToken().Text;
        }

        var expectedChildren
            = expected
                .ChildNodesAndTokens();

        var reparsedChildren
            = reparsed
                .ChildNodesAndTokens();

        if (expectedChildren.Count != reparsedChildren.Count)
        {
            return false;
        }

        for (
            var index = 0;
            index < expectedChildren.Count;
            index++)
        {
            if (!HaveTheSameShape(
                expectedChildren[index],
                reparsedChildren[index]))
            {
                return false;
            }
        }

        return true;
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
            node,
            parenthesizedExpressionSyntax);
    }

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

        if (expressionSyntax is ConditionalAccessExpressionSyntax
            && IsReceiverOfAPostfixOperator(original))
        {
            return false;
        }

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
                CommentTrivia.IsPlain)
            || parenthesizedExpression
                .Expression
                .GetLeadingTrivia()
                .Any(
                    CommentTrivia.IsPlain)
            || parenthesizedExpression
                .Expression
                .GetTrailingTrivia()
                .Any(
                    CommentTrivia.IsPlain)
            || parenthesizedExpression
                .CloseParenToken
                .LeadingTrivia
                .Any(
                    CommentTrivia.IsPlain);

    /// <summary>
    /// True when the parens are the operand a postfix operator applies to: the receiver of
    /// a member access, element access, call or <c>?.</c>, or the operand of a postfix
    /// <c>!</c>, <c>++</c> or <c>--</c>. Unwrapped, a null-conditional access there takes
    /// the operator into its chain.
    /// </summary>
    private static bool IsReceiverOfAPostfixOperator(
        ParenthesizedExpressionSyntax parenthesizedExpression)
        => parenthesizedExpression
            .Parent switch
        {
            MemberAccessExpressionSyntax memberAccess =>
                memberAccess.Expression == parenthesizedExpression,
            ElementAccessExpressionSyntax elementAccess =>
                elementAccess.Expression == parenthesizedExpression,
            InvocationExpressionSyntax invocation =>
                invocation.Expression == parenthesizedExpression,
            ConditionalAccessExpressionSyntax conditionalAccess =>
                conditionalAccess.Expression == parenthesizedExpression,
            PostfixUnaryExpressionSyntax => true,
            _ => false,
        };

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
    /// Replaces the parenthesized node with its inner expression, preserving the outer
    /// leading and trailing trivia so spacing around the (former) parens survives. Where
    /// nothing but the parens stood between the inner expression and a word next to it, as in
    /// <c>return(x)</c> or <c>(x)is string</c>, a space takes their place: <c>returnx</c> is a
    /// name of its own.
    /// </summary>
    /// <param name="original">
    /// The pre-rewrite node; the tokens either side of it are read.
    /// </param>
    /// <param name="rewritten">
    /// The post-rewrite node, whose inner expression is kept.
    /// </param>
    private static ExpressionSyntax Unwrap(
        ParenthesizedExpressionSyntax original,
        ParenthesizedExpressionSyntax rewritten)
    {
        var expressionSyntax
            = rewritten
                .Expression;

        var leadingTrivia
            = rewritten
                .GetLeadingTrivia();

        var previousToken
            = original
                .GetFirstToken()
                .GetPreviousToken();

        if (NeedsSeparatingSpace(
            after: leadingTrivia,
            before: previousToken.TrailingTrivia,
            left: previousToken,
            right: expressionSyntax.GetFirstToken()))
        {
            leadingTrivia
                = SyntaxFactory
                    .TriviaList(
                        SyntaxFactory.Space);
        }

        var trailingTrivia
            = rewritten
                .GetTrailingTrivia();

        var nextToken
            = original
                .GetLastToken()
                .GetNextToken();

        if (NeedsSeparatingSpace(
            after: nextToken.LeadingTrivia,
            before: trailingTrivia,
            left: expressionSyntax.GetLastToken(),
            right: nextToken))
        {
            trailingTrivia
                = SyntaxFactory
                    .TriviaList(
                        SyntaxFactory.Space);
        }

        return expressionSyntax
            .WithLeadingTrivia(
                leadingTrivia)
            .WithTrailingTrivia(
                trailingTrivia);
    }

    // Whether dropping the parenthesis would run `left` into `right`: nothing between them
    // (`before` is left's trailing trivia, `after` is right's leading trivia) and a word
    // character on each side.
    private static bool NeedsSeparatingSpace(
        SyntaxTriviaList after,
        SyntaxTriviaList before,
        SyntaxToken left,
        SyntaxToken right)
        => IsEmpty(
            before)
            && IsEmpty(
                after)
            && RunTogether(
                left,
                right);

    private static bool IsEmpty(
        SyntaxTriviaList syntaxTriviaList)
        => syntaxTriviaList.ToFullString().Length == 0;

    // Whether the two tokens, written with nothing between them, would read as one: a word
    // character (letter, digit or underscore) on each side.
    private static bool RunTogether(
        SyntaxToken leftToken,
        SyntaxToken rightToken)
        => leftToken.Text.Length > 0
            && rightToken.Text.Length > 0
            && SyntaxFacts
                .IsIdentifierPartCharacter(
                    leftToken
                        .Text[^1])
            && SyntaxFacts
                .IsIdentifierPartCharacter(
                    rightToken
                        .Text[0]);
}
