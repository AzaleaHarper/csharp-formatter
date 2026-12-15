using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="TryStatementSyntax"/>. Spec § 4.5 (Allman everywhere
/// — each <c>try</c>/<c>catch</c>/<c>finally</c> keyword on its own line, body in
/// braces; same shape as <c>else</c>/<c>else if</c> in
/// <see cref="IfStatementVisitor"/>).
/// </summary>
/// <remarks>
/// A <see cref="CatchClauseSyntax"/> always carries a <see cref="BlockSyntax"/> body
/// (language-enforced), so there is no bare-body catch case to throw on. The optional
/// <see cref="CatchClauseSyntax.Declaration"/> renders on the <c>catch</c> line; the
/// optional <see cref="CatchClauseSyntax.Filter"/> (the <c>when (expr)</c> clause)
/// renders on its OWN line below the declaration at the same indent (Plan 4 Task 24e
/// rule 4).
/// </remarks>
internal static class TryStatementVisitor
{
    public static Doc Build(
        TryStatementSyntax @try)
    {
        List<Doc> docList
            = new(
                2 + @try.Catches.Count + 1)
            {
                new DocText(
                    "try"),
                BlockVisitor
                    .Build(
                        @try.Block),
            };

        AppendCatches(
            @try.Catches,
            docList);

        AppendFinally(
            docList,
            @try.Finally);

        return new DocConcat(
            docList);
    }

    private static void AppendCatches(
        SyntaxList<CatchClauseSyntax> catches,
        List<Doc> docList)
    {
        foreach (var @catch in catches)
        {
            docList
                .Add(
                    BuildCatch(
                        @catch));
        }
    }

    private static DocConcat BuildCatch(
        CatchClauseSyntax @catch)
    {
        // Spec § 4.5 Allman: the `catch (...)` clause on its own line above the body
        // brace. Plan 4 Task 24e rule 4: a `when (expr)` filter renders on its OWN
        // line below the declaration, at the same indent as `catch`.
        List<Doc> docList
            = new(
                4)
            {
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    CatchDeclarationText(
                        @catch)),
            };

        AppendFilterLine(
            docList,
            @catch.Filter);

        docList
            .Add(
                BlockVisitor
                    .Build(
                        @catch.Block));

        return new DocConcat(
            docList);
    }

    private static string CatchDeclarationText(
        CatchClauseSyntax @catch)
    {
        // `catch` plus its optional `(T ex)` declaration, joined with a single space.
        // Each piece gets its own NormalizeWhitespace pass so spacing INSIDE the piece
        // is canonical without disturbing the boundary between pieces.
        List<string> pieces
            = new()
            {
                "catch"
            };

        AppendDeclaration(
            @catch.Declaration,
            pieces);

        return string
            .Join(
                " ",
                pieces);
    }

    private static void AppendDeclaration(
        CatchDeclarationSyntax? declaration,
        List<string> pieces)
    {
        if (declaration is null)
        {
            return;
        }

        pieces
            .Add(
                declaration
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim());
    }

    private static void AppendFilterLine(
        List<Doc> docList,
        CatchFilterClauseSyntax? filter)
    {
        if (filter is null)
        {
            return;
        }

        docList
            .Add(
                new DocLine(
                    LineMode.Hard));

        // The filter stays on its line while the line fits, and otherwise its condition
        // breaks as an if condition does (wrap to 80).
        docList
            .Add(
                FlatWhileItFits
                    .Build(
                        filter,
                        new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    filter)
                                .Trim()),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        "when "),
                                    ConditionDoc
                                        .Build(
                                            filter.OpenParenToken,
                                            filter.FilterExpression)
                                ])));
    }

    private static void AppendFinally(
        List<Doc> docList,
        FinallyClauseSyntax? @finally)
    {
        if (@finally is null)
        {
            return;
        }

        docList
            .Add(
                BuildFinally(
                    @finally));
    }

    private static DocConcat BuildFinally(
        FinallyClauseSyntax @finally)
        // Spec § 4.5 Allman: `finally` keyword on its own line above the body brace.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "finally"),
                BlockVisitor
                    .Build(
                        @finally.Block),
            ]);
}
