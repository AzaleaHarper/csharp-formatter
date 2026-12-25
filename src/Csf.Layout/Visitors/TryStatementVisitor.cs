using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a try statement: <c>try</c>, each <c>catch</c> and <c>finally</c> on its
/// own line above an Allman body (spec § 5), a <c>when</c> filter on its own line below the
/// catch declaration.
/// </summary>
internal static class TryStatementVisitor
{
    public static Doc Build(
        TryStatementSyntax @try)
    {
        List<Doc> docList
            = new(
                2
                    + @try
                        .Catches
                        .Count
                    + 1)
            {
                new DocText("try"),
                BlockVisitor.BuildAfterHeader(@try.Block),
                CommentAfterInnerBrace(@try.Block),
            };

        AppendCatches(
            @try.Catches,
            docList);

        AppendFinally(
            docList,
            @try.Finally);

        return new DocConcat(docList);
    }

    private static void AppendCatches(
        SyntaxList<CatchClauseSyntax> catches,
        List<Doc> docList)
    {
        foreach (var @catch in catches)
        {
            docList.Add(
                BuildCatch(@catch));
        }
    }

    private static DocConcat BuildCatch(
        CatchClauseSyntax @catch)
    {
        List<Doc> docList
            = new(4)
            {
                DocLine.Hard,
                new DocText(
                    CatchDeclarationText(@catch)),
            };

        AppendFilterLine(
            docList,
            @catch.Filter);

        docList.Add(
            BlockVisitor.BuildAfterHeader(@catch.Block));

        docList.Add(
            CommentAfterInnerBrace(@catch.Block));

        return new DocConcat(docList);
    }

    private static string CatchDeclarationText(
        CatchClauseSyntax @catch)
    {
        List<string> pieces
            = new()
            {
                "catch",
            };

        AppendDeclaration(
            @catch.Declaration,
            pieces);

        return string.Join(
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

        pieces.Add(
            NormalizedText.FlatText(declaration));
    }

    private static void AppendFilterLine(
        List<Doc> docList,
        CatchFilterClauseSyntax? filter)
    {
        if (filter is null)
        {
            return;
        }

        // The comment at the end of the `catch` line stays there, above the filter's line.
        docList.Add(
            CommentVisitor.BuildSameLineTrailing(
                filter
                    .WhenKeyword
                    .GetPreviousToken()));

        docList.Add(DocLine.Hard);

        docList.Add(
            CommentVisitor.BuildLeading(filter.WhenKeyword));

        docList.Add(
            new DocConcat(
                [
                    new DocText("when "),
                    ConditionDoc.Build(
                        filter.OpenParenToken,
                        filter.FilterExpression),
                ]));
    }

    // The comment at the end of a `}` line that a `catch` or a `finally` follows stays there
    // (spec § 5). The statement's last `}` leaves its comment to the caller, as every
    // statement does.
    private static Doc CommentAfterInnerBrace(
        BlockSyntax block)
        => block
            .CloseBraceToken
            .GetNextToken()
            .Parent is CatchClauseSyntax or FinallyClauseSyntax
        ? CommentVisitor.BuildSameLineTrailing(block.CloseBraceToken)
        : DocEmpty.Instance;

    private static void AppendFinally(
        List<Doc> docList,
        FinallyClauseSyntax? @finally)
    {
        if (@finally is null)
        {
            return;
        }

        docList.Add(
            BuildFinally(@finally));
    }

    private static DocConcat BuildFinally(
        FinallyClauseSyntax @finally)
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText("finally"),
                BlockVisitor.BuildAfterHeader(@finally.Block),
            ]);
}
