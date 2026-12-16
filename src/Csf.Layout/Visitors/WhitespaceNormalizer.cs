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
/// element type from its rank (<c>object? []</c>) and a function pointer type from what
/// follows it (<c>new delegate*&lt;int, int&gt; [2]</c>, <c>delegate*&lt;int, int&gt; *</c>,
/// <c>sizeof(delegate*&lt;int, int&gt; )</c>). csf renders many nodes as normalized text,
/// so these reached its output (<c>B()is null</c> 55 times in three real-world repos,
/// 2026-12-12). It also takes out the space Roslyn puts after the <c>with</c> of a C# 15
/// collection argument (<c>[with (capacity), x]</c>): csf hugs it like a call. And it ends
/// the line after a lambda's attribute list as after a declaration's; a lambda is an
/// expression, so its attributes stay on its line (<c>[Pure] static (int x) =&gt; x</c>).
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
                    || IsSpaceAfterANullableType(previous, token)
                    || IsSpaceAfterAFunctionPointerType(previous, token))
                {
                    // Empty: the token's trailing whitespace goes. Only all-whitespace
                    // trivia gets here, so a comment after the token is never touched.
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

        return KeepLambdaAttributesOnTheirLine(
            node,
            respaced is null
                ? normalized
                : normalized
                    .ReplaceTokens(
                        respaced.Keys,
                        (original, token) =>
                            token
                                .WithTrailingTrivia(
                                    respaced[original])));
    }

    // The `with` of a C# 15 collection argument element followed by bare spacing; trivia
    // holding a comment is left alone.
    private static bool IsSpacedWithElementKeyword(
        SyntaxToken token)
        => token
            .IsKind(
                SyntaxKind.WithKeyword)
            && token.Parent is WithElementSyntax
            && IsSpacing(
                token.TrailingTrivia);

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

    /// <summary>
    /// Roslyn spaces every comma, even before an omitted array size or type argument,
    /// which reads as <c>int[, ]</c> and <c>Dictionary&lt;, &gt;</c>.
    /// </summary>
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
            && IsSpacing(
                left.TrailingTrivia);

    /// <summary>
    /// Roslyn spaces the <c>?</c> of a nullable type from the token after it: an array's rank
    /// reads as <c>object? []</c> for <c>object?[]</c> (1,100 lines in one real-world repo,
    /// 2026-12-12), and the close of a cast, a <c>typeof</c>, a <c>default</c> or a tuple type
    /// as <c>(int? )x</c>, <c>typeof(int? )</c>, <c>default(int? )</c> and
    /// <c>(int? , string? )</c> (184 lines in one real-world repo, 2026-12-14). A null-conditional
    /// <c>x?[0]</c> is an expression, not a type: its <c>?</c> is not a
    /// <see cref="NullableTypeSyntax"/> token and is left alone.
    /// </summary>
    private static bool IsSpaceAfterANullableType(
        SyntaxToken left,
        SyntaxToken right)
        => left
            .IsKind(
                SyntaxKind.QuestionToken)
            && left.Parent is NullableTypeSyntax
            && right
                .Kind() switch
            {
                SyntaxKind.CloseParenToken
                    or SyntaxKind.CommaToken => true,
                SyntaxKind.OpenBracketToken =>
                    right.Parent is ArrayRankSpecifierSyntax,
                _ => false,
            }
            && IsSpacing(
                left.TrailingTrivia);

    /// <summary>
    /// Roslyn glues a generic's closing <c>&gt;</c> to the token after it (<c>new Func&lt;int&gt;[2]</c>,
    /// <c>Func&lt;int&gt;*</c>) but spaces a function pointer's: <c>new delegate*&lt;int, int&gt; [2]</c>,
    /// a pointer to one as <c>delegate*&lt;int, int&gt; *</c>, and <c>sizeof(delegate*&lt;int, int&gt; )</c>
    /// (2026-12-16). A cast's <c>)</c> is already glued. An array creation, a cast and a
    /// parameter render their type as normalized text, so the space reached csf's output;
    /// a declared array type never did, since <see cref="TypeReferenceVisitor"/> writes its
    /// rank itself.
    /// </summary>
    private static bool IsSpaceAfterAFunctionPointerType(
        SyntaxToken left,
        SyntaxToken right)
        => left
            .IsKind(
                SyntaxKind.GreaterThanToken)
            && left.Parent is FunctionPointerParameterListSyntax
            && right
                .Kind() switch
            {
                SyntaxKind.CloseParenToken
                    or SyntaxKind.CommaToken
                    or SyntaxKind.GreaterThanToken => true,
                SyntaxKind.OpenBracketToken =>
                    right.Parent is ArrayRankSpecifierSyntax,
                SyntaxKind.AsteriskToken => right.Parent is PointerTypeSyntax,
                _ => false,
            }
            && IsSpacing(
                left.TrailingTrivia);

    // Some whitespace and nothing else: a comment or a line break is never touched.
    private static bool IsSpacing(
        SyntaxTriviaList trivia)
        => trivia.Count > 0
            && trivia
                .All(static piece => piece.IsKind(SyntaxKind.WhitespaceTrivia));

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
                    closesAfter: IsListOrStatementCloser(
                        next),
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

    /// <summary>
    /// A token no space goes before: a comma, a semicolon, or a closing bracket of any kind.
    /// </summary>
    private static bool IsListOrStatementCloser(
        SyntaxToken token)
        => token
            .Kind() is SyntaxKind.CommaToken
                or SyntaxKind.SemicolonToken
                or SyntaxKind.CloseParenToken
                or SyntaxKind.CloseBracketToken
                or SyntaxKind.CloseBraceToken;

    // Roslyn breaks the line before a lambda's attribute lists and after each of them, as it does
    // around a declaration's. The lists stay on the lambda's line instead: after each list one
    // space, the indentation before the next token gone; before the first list the break goes
    // too, unless Roslyn makes it with no attribute lists there (an initializer starts each
    // element on a line of its own): <paramref name="node"/> normalized with them left out says.
    // Only bare line breaks and whitespace are touched; a comment keeps its line.
    private static TNode KeepLambdaAttributesOnTheirLine<TNode>(
        TNode node,
        TNode normalized)
        where TNode : SyntaxNode
    {
        var attributed
            = normalized
                .DescendantNodesAndSelf()
                .OfType<LambdaExpressionSyntax>()
                .Where(
                    static lambda =>
                        lambda.AttributeLists.Count > 0)
                .ToList();

        if (attributed.Count == 0)
        {
            return normalized;
        }

        var counterparts
            = CounterpartsWithoutLambdaAttributes(
                node,
                normalized);

        Dictionary<SyntaxToken, SyntaxTriviaList> trailing
            = [];

        HashSet<SyntaxToken> unindented
            = [];

        foreach (var lambda in attributed)
        {
            var first
                = lambda
                    .AttributeLists[0]
                    .OpenBracketToken;

            var before
                = first
                    .GetPreviousToken();

            var after
                = lambda
                    .AttributeLists[^1]
                    .CloseBracketToken
                    .GetNextToken();

            if (before.RawKind != 0
                && IsALineBreak(before.TrailingTrivia, first.LeadingTrivia)
                && !BreaksWithoutTheLists(after, before, counterparts))
            {
                trailing[before]
                    = before
                        .IsKind(
                            SyntaxKind.OpenParenToken)
                        || before
                            .IsKind(
                                SyntaxKind.OpenBracketToken)
                        ? SyntaxTriviaList.Empty
                        : SyntaxFactory
                            .TriviaList(
                                SyntaxFactory.Space);

                unindented
                    .Add(
                        first);
            }

            foreach (var list in lambda
                    .AttributeLists)
            {
                var closing
                    = list
                        .CloseBracketToken;

                var next
                    = closing
                        .GetNextToken();

                if (IsALineBreak(closing.TrailingTrivia, next.LeadingTrivia))
                {
                    trailing[closing]
                        = SyntaxFactory
                            .TriviaList(
                                SyntaxFactory.Space);

                    unindented
                        .Add(
                            next);
                }
            }
        }

        if (trailing.Count == 0)
        {
            return normalized;
        }

        return normalized
            .ReplaceTokens(
                trailing
                    .Keys
                    .Concat(
                        unindented)
                    .Distinct(),
                (original, token) =>
                    {
                        if (unindented.Contains(original))
                        {
                            token
                                = token
                                    .WithLeadingTrivia();
                        }

                        return trailing
                            .TryGetValue(
                                original,
                                out var replacement)
                            ? token
                                .WithTrailingTrivia(
                                    replacement)
                            : token;
                    });
    }

    // Each token of normalized, outside a lambda's attribute lists, paired with the same token
    // of node normalized with those lists left out: the two hold the same tokens in the same
    // order but for the lists.
    private static Dictionary<SyntaxToken, SyntaxToken> CounterpartsWithoutLambdaAttributes(
        SyntaxNode node,
        SyntaxNode normalized)
    {
        var without
            = node
                .ReplaceNodes(
                    node
                        .DescendantNodesAndSelf()
                        .OfType<LambdaExpressionSyntax>()
                        .Where(
                            static lambda =>
                                lambda.AttributeLists.Count > 0),
                    static (_, rewritten) =>
                        rewritten
                            .WithAttributeLists(
                                default))
                .NormalizeWhitespace();

        Dictionary<SyntaxToken, SyntaxToken> counterparts
            = [];

        using var others
            = without
                .DescendantTokens()
                .GetEnumerator();

        foreach (var token in normalized
                .DescendantTokens()
                .Where(static token => !IsInALambdasAttributeList(token)))
        {
            if (!others
                .MoveNext())
            {
                break;
            }

            counterparts[token]
                = others
                    .Current;
        }

        return counterparts;
    }

    private static bool IsInALambdasAttributeList(
        SyntaxToken token)
        => token
            .Parent is { } parent
            && parent
                .AncestorsAndSelf()
                .Any(
                    static ancestor =>
                        ancestor is AttributeListSyntax
                        {
                            Parent: LambdaExpressionSyntax
                        });

    // A line break between two tokens: only line breaks and whitespace between them, one at
    // least a line break.
    private static bool IsALineBreak(
        SyntaxTriviaList after,
        SyntaxTriviaList before)
        => (after
            .Any(
                SyntaxKind.EndOfLineTrivia)
            || before
                .Any(
                    SyntaxKind.EndOfLineTrivia))
            && IsBareSpacing(
                after)
            && IsBareSpacing(
                before);

    private static bool IsBareSpacing(
        SyntaxTriviaList trivia)
        => trivia
            .All(
                static item =>
                    item
                        .IsKind(
                            SyntaxKind.EndOfLineTrivia)
                    || item
                        .IsKind(
                            SyntaxKind.WhitespaceTrivia));

    // Whether Roslyn breaks the line between the token before a lambda's attribute lists and
    // the one after them when the lists are not there. Unknown counts as no: the break was the
    // lists'.
    private static bool BreaksWithoutTheLists(
        SyntaxToken after,
        SyntaxToken before,
        Dictionary<SyntaxToken, SyntaxToken> counterparts)
        => counterparts
            .TryGetValue(
                before,
                out var beforeWithout)
            && counterparts
                .TryGetValue(
                    after,
                    out var afterWithout)
            && (beforeWithout
                .TrailingTrivia
                .Any(
                    SyntaxKind.EndOfLineTrivia)
                || afterWithout
                    .LeadingTrivia
                    .Any(
                        SyntaxKind.EndOfLineTrivia));
}
