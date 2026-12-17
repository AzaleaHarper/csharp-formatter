using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes parentheses whose removal cannot change precedence, associativity or the meaning
/// of the surrounding expression (spec § 9, § 12), such as <c>return (x);</c> and
/// <c>a + (b * c)</c>.
/// </summary>
/// <remarks>
/// <para>
/// Parens go only in three provably safe cases: around a primary expression, which binds
/// tighter than any operator; where the parent has no operator competing for the inner
/// expression (a statement, <c>return</c>, argument, initializer); or inside a binary
/// operator when the inner binary operator binds strictly tighter. Equal precedence keeps
/// the parens, since associativity could shift the evaluation.
/// </para>
/// <para>
/// A null-conditional access is primary but its chain runs on: <c>(a?.b).c</c> reads
/// <c>c</c> on the result, null included, while <c>a?.b.c</c> skips it. So parens around a
/// null-conditional access stay wherever an operator the chain would take in (member or
/// element access, call, postfix <c>!</c>, <c>++</c>, <c>--</c>, <c>?.</c>) applies to them.
/// </para>
/// <para>
/// Text without the parens can parse as something else: <c>F((a &lt; b), c &gt; (-d))</c>
/// becomes a call of a generic <c>a&lt;b, c&gt;</c>, <c>((/*c*/f))(y)</c> a cast of
/// <c>(y)</c> to a type <c>f</c>. Each member whose parens changed is therefore parsed again
/// from its own text and keeps all its parens unless the parse gives back the rewritten
/// tree; the whole file is checked the same way last, for the parens outside any member.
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
            || ReferenceEquals(
                visitedNode,
                node)
            || !IsCheckedOnItsOwn(
                node))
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
                CompilationUnitSyntax => SyntaxFactory
                    .ParseCompilationUnit(
                        text,
                        options: (CSharpParseOptions)parseOptions),
                GlobalStatementSyntax => SyntaxFactory
                    .ParseStatement(
                        text,
                        consumeFullText: true,
                        options: parseOptions),
                _ => SyntaxFactory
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

    // Not IsEquivalentTo: it tells apart an absent token held one way by a rewriter and
    // another by the parser, which is no difference in what a parse decides.
    private static bool HaveTheSameShape(
        SyntaxNodeOrToken expected,
        SyntaxNodeOrToken reparsed)
    {
        if (expected.RawKind != reparsed.RawKind)
        {
            return false;
        }

        if (expected
            .IsToken)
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

    // The rewritten node is detached and carries no parent, so parent context is read from
    // the original; the inner expression is read from the rewritten node so that parens
    // already stripped this pass are seen.
    private static bool ParensAreRedundant(
        ParenthesizedExpressionSyntax original,
        ParenthesizedExpressionSyntax rewritten)
    {
        if (HasCommentInsideTheParens(
            rewritten))
        {
            return false;
        }

        var expressionSyntax
            = rewritten
                .Expression;

        if (expressionSyntax is ConditionalAccessExpressionSyntax
            && IsReceiverOfAPostfixOperator(
                original))
        {
            return false;
        }

        if (IsPrimaryExpression(
            expressionSyntax))
        {
            return true;
        }

        if (ParentIsNoOperatorContext(
            original))
        {
            return true;
        }

        return InnerOutbindsParentOperator(
            expressionSyntax,
            original);
    }

    // Unwrap replaces the inner expression's outer trivia with the parens' own, so a comment
    // anywhere just inside the parens would be lost with them.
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

    private static bool IsReceiverOfAPostfixOperator(
        ParenthesizedExpressionSyntax parenthesizedExpression)
        => parenthesizedExpression
            .Parent switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess
                .Expression
                == parenthesizedExpression,
            ElementAccessExpressionSyntax elementAccess => elementAccess
                .Expression
                == parenthesizedExpression,
            InvocationExpressionSyntax invocation => invocation
                .Expression
                == parenthesizedExpression,
            ConditionalAccessExpressionSyntax conditionalAccess => conditionalAccess
                .Expression
                == parenthesizedExpression,
            PostfixUnaryExpressionSyntax => true,
            _ => false,
        };

    // A nested ParenthesizedExpressionSyntax counts, so `((x))` collapses one layer per visit.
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
                innerBinary
                    .Kind());

        var parentPrecedence
            = BinaryPrecedence(
                parentBinary
                    .Kind());

        return innerPrecedence > parentPrecedence;
    }

    // An unknown kind is 0, the loosest, so it never qualifies as binding strictly tighter.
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

    // Where nothing but the parens stood between the inner expression and a word next to it,
    // as in `return(x)` or `(x)is string`, a space takes their place: `returnx` is a name.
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
            left: previousToken,
            leftTrailing: previousToken
                .TrailingTrivia,
            right: expressionSyntax
                .GetFirstToken(),
            rightLeading: leadingTrivia))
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
            left: expressionSyntax
                .GetLastToken(),
            leftTrailing: trailingTrivia,
            right: nextToken,
            rightLeading: nextToken
                .LeadingTrivia))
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

    private static bool NeedsSeparatingSpace(
        SyntaxToken left,
        SyntaxTriviaList leftTrailing,
        SyntaxToken right,
        SyntaxTriviaList rightLeading)
        => IsEmpty(
            leftTrailing)
            && IsEmpty(
                rightLeading)
            && RunTogether(
                left,
                right);

    private static bool IsEmpty(
        SyntaxTriviaList syntaxTriviaList)
        => syntaxTriviaList.ToFullString().Length == 0;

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
