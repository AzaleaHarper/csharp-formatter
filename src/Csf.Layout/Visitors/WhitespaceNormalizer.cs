using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Roslyn's <c>NormalizeWhitespace</c> with the spaces it leaves out put back. Its
/// separator rules glue a word to some tokens before it (<c>B()is null</c>,
/// <c>x!with { }</c>, <c>n++is 1</c>, <c>{ }when</c>, <c>catch (E)when</c>,
/// <c>(a, b)in xs</c>, <c>F(v)select v</c>) and a bracket to some words
/// (<c>var(a, b)</c>, <c>return[1, 2]</c>), and it spaces a comma before an omitted
/// array size or type argument (<c>int[, ]</c>, <c>Dictionary&lt;, &gt;</c>) and a nullable
/// element type from its rank (<c>object? []</c>). csf renders many nodes as normalized text,
/// so these reached its output (<c>B()is null</c> 55 times in three real-world repos,
/// 2026-12-12). It also takes out the space Roslyn puts after the <c>with</c> of a C# 15
/// collection argument (<c>[with (capacity), x]</c>): csf hugs it like a call.
/// Every visitor normalizes through <see cref="NormalizeSpacing{TNode}"/>;
/// a test keeps <c>NormalizeWhitespace</c> out of the rest of Csf.Layout.
/// </summary>
internal static class WhitespaceNormalizer
{
    /// <summary>
    /// <paramref name="node"/> normalized by Roslyn, then one space between each pair of
    /// tokens it glued that C# style keeps apart. A cast stays glued (<c>(int)x</c>).
    /// </summary>
    public static TNode NormalizeSpacing<TNode>(
        this TNode node)
        where TNode : SyntaxNode
    {
        var normalized
            = node
                .NormalizeWhitespace();

        Dictionary<SyntaxToken, SyntaxTriviaList>? respaced
            = null;

        var previous
            = default(SyntaxToken);

        foreach (var token in normalized
                .DescendantTokens())
        {
            if (IsSpacedWithElementKeyword(token))
            {
                (respaced
                    ??= [])[token]
                    = SyntaxTriviaList.Empty;
            }

            if (previous.RawKind != 0
                && token.LeadingTrivia.Count == 0)
            {
                if (previous.TrailingTrivia.Count == 0
                    && NeedsSpaceBetween(previous, token))
                {
                    (respaced
                        ??= [])[previous]
                        = SyntaxFactory
                            .TriviaList(
                                SyntaxFactory.Space);
                }
                else if (IsSpaceBeforeAnOmittedSize(previous, token)
                    || IsSpaceBeforeANullableElementsRank(previous, token))
                {
                    // Empty: the comma's trailing whitespace goes. Only all-whitespace
                    // trivia gets here, so a comment after the comma is never touched.
                    (respaced
                        ??= [])[previous]
                        = SyntaxTriviaList.Empty;
                }
            }

            previous
                = token;
        }

        RespaceInlineBlockComments(
            node,
            normalized,
            ref respaced);

        return respaced is null
            ? normalized
            : normalized
                .ReplaceTokens(
                    respaced.Keys,
                    (original, token) =>
                        token
                            .WithTrailingTrivia(
                                respaced[original]));
    }

    // The `with` of a C# 15 collection argument element followed by bare spacing; trivia
    // holding a comment is left alone.
    private static bool IsSpacedWithElementKeyword(
        SyntaxToken token)
        => token
            .IsKind(
                SyntaxKind.WithKeyword)
            && token.Parent is WithElementSyntax
            && token.TrailingTrivia.Count > 0
            && token
                .TrailingTrivia
                .All(
                    static trivia =>
                        trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia));

    private static bool NeedsSpaceBetween(
        SyntaxToken left,
        SyntaxToken right)
    {
        if (IsWord(right))
        {
            return SeparatesFromAWord(
                left);
        }

        if (right.IsKind(SyntaxKind.OpenParenToken))
        {
            // `var (a, b) = t;`, `foreach (var (a, b) in xs)`, `x is var (a, b)`.
            return right.Parent is ParenthesizedVariableDesignationSyntax
                && (left
                    .IsKind(
                        SyntaxKind.IdentifierToken)
                    || left
                        .IsKind(
                            SyntaxKind.VarKeyword));
        }

        // `return [1, 2];`, `yield return [];`, `case [1, 2]:`.
        return right
            .IsKind(
                SyntaxKind.OpenBracketToken)
            && IsListBracket(
                right)
            && SyntaxFacts
                .IsKeywordKind(
                    left.Kind());
    }

    private static bool IsWord(
        SyntaxToken token)
        => token
            .IsKind(
                SyntaxKind.IdentifierToken)
            || SyntaxFacts
                .IsKeywordKind(
                    token.Kind());

    private static bool SeparatesFromAWord(
        SyntaxToken left)
    {
        if (left.IsKind(SyntaxKind.CloseParenToken))
        {
            // `B() is null`, `x with { }`, `catch (E) when`, `(a, b) in xs`,
            // `F(v) select v`; a cast stays glued: `(int)x`.
            return left
                .Parent is not CastExpressionSyntax;
        }

        // `{ } when`; `x! is null`, `n++ is 1`.
        return left
            .IsKind(
                SyntaxKind.CloseBraceToken)
            || left.Parent is PostfixUnaryExpressionSyntax;
    }

    private static bool IsListBracket(
        SyntaxToken openBracket)
        => openBracket.Parent is CollectionExpressionSyntax
            || openBracket.Parent is ListPatternSyntax;

    private static bool IsSpaceBeforeAnOmittedSize(
        SyntaxToken left,
        SyntaxToken right)
        => left
            .IsKind(
                SyntaxKind.CommaToken)
            && (right
                .IsKind(
                    SyntaxKind.OmittedArraySizeExpressionToken)
                || right
                    .IsKind(
                        SyntaxKind.OmittedTypeArgumentToken))
            && left
                .TrailingTrivia
                .All(
                    static trivia =>
                        trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia));

    /// <summary>
    /// Roslyn spaces every comma, even before an omitted array size or type argument,
    /// which reads as <c>int[, ]</c> and <c>Dictionary&lt;, &gt;</c>.
    /// </summary>
    /// <summary>
    /// Roslyn spaces the <c>?</c> of a nullable element type from the array's rank, which
    /// reads as <c>object? []</c> for <c>object?[]</c> (1,100 lines in one real-world repo,
    /// 2026-12-12). A null-conditional <c>x?[0]</c> is an expression, not a type: its
    /// <c>?</c> is not a <see cref="NullableTypeSyntax"/> token and is left alone.
    /// </summary>
    private static bool IsSpaceBeforeANullableElementsRank(
        SyntaxToken left,
        SyntaxToken right)
        => left
            .IsKind(
                SyntaxKind.QuestionToken)
            && left.Parent is NullableTypeSyntax
            && right
                .IsKind(
                    SyntaxKind.OpenBracketToken)
            && right.Parent is ArrayRankSpecifierSyntax
            && left
                .TrailingTrivia
                .All(
                    static trivia =>
                        trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia));

    /// <summary>
    /// Puts back the spacing an inline block comment was written with. Roslyn spaces a
    /// comment that follows a bracket on the wrong side: <c>F(/* a */ 1)</c> normalized to
    /// <c>F( /* a */1)</c> (2026-12-12). A token whose trailing trivia holds block comments
    /// on its own line keeps that trivia as written, each run of spaces as one, and no space
    /// before a closing <c>,</c> <c>;</c> <c>)</c> <c>]</c> <c>}</c> (as Roslyn writes
    /// <c>F(1 /* b */, 2)</c>). Only where Roslyn kept the same comments on the same token;
    /// anything else it moved is left as it normalized it.
    /// </summary>
    private static void RespaceInlineBlockComments(
        SyntaxNode node,
        SyntaxNode normalized,
        ref Dictionary<SyntaxToken, SyntaxTriviaList>? respaced)
    {
        using var sourceTokens
            = node
                .DescendantTokens()
                .GetEnumerator();

        using var normalizedTokens
            = normalized
                .DescendantTokens()
                .GetEnumerator();

        while (sourceTokens
                .MoveNext()
            && normalizedTokens
                .MoveNext())
        {
            var source
                = sourceTokens
                    .Current;

            var target
                = normalizedTokens
                    .Current;

            if (!IsInlineBlockCommentTrivia(source.TrailingTrivia)
                || !SameComments(target.TrailingTrivia, source.TrailingTrivia))
            {
                continue;
            }

            var next
                = target
                    .GetNextToken();

            (respaced
                ??= [])[target]
                = AsWritten(
                    closesAfter: next
                        .IsKind(
                            SyntaxKind.CommaToken)
                        || next
                            .IsKind(
                                SyntaxKind.SemicolonToken)
                        || next
                            .IsKind(
                                SyntaxKind.CloseParenToken)
                        || next
                            .IsKind(
                                SyntaxKind.CloseBracketToken)
                        || next
                            .IsKind(
                                SyntaxKind.CloseBraceToken),
                    source: source.TrailingTrivia);
        }
    }

    private static bool IsInlineBlockCommentTrivia(
        SyntaxTriviaList triviaList)
        => triviaList
            .Any(trivia => trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            && triviaList
                .All(
                    trivia =>
                        trivia
                            .IsKind(
                                SyntaxKind.WhitespaceTrivia)
                        || trivia
                            .IsKind(
                                SyntaxKind.MultiLineCommentTrivia)
                            && !trivia
                                .ToFullString()
                                .Contains(
                                    '\n'));

    private static bool SameComments(
        SyntaxTriviaList normalized,
        SyntaxTriviaList source)
        => source
            .Where(trivia => trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            .Select(trivia => trivia.ToFullString())
            .SequenceEqual(
                normalized
                    .Where(
                        trivia =>
                            !trivia
                                .IsKind(
                                    SyntaxKind.WhitespaceTrivia))
                    .Select(trivia => trivia.ToFullString()));

    private static SyntaxTriviaList AsWritten(
        bool closesAfter,
        SyntaxTriviaList source)
    {
        List<SyntaxTrivia> trivia
            = [];

        foreach (var item in source)
        {
            if (!item
                .IsKind(
                    SyntaxKind.WhitespaceTrivia))
            {
                trivia
                    .Add(
                        item);
            }
            else if (trivia.Count == 0
                || !trivia[^1]
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia))
            {
                trivia
                    .Add(
                        SyntaxFactory.Space);
            }
        }

        if (closesAfter
            && trivia.Count > 0
            && trivia[^1]
                .IsKind(
                    SyntaxKind.WhitespaceTrivia))
        {
            trivia
                .RemoveAt(
                    trivia.Count - 1);
        }

        return SyntaxFactory
            .TriviaList(
                trivia);
    }
}
