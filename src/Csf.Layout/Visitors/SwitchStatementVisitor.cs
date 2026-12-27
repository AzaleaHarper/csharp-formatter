using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a switch statement: <c>case</c> one level in from <c>switch</c>, each
/// body in braces one level deeper (spec § 5).
/// </summary>
/// <remarks>
/// The braces are added upstream by <see cref="Rewriters.CaseBodyBraceRewriter"/>. A switch
/// whose sections share a name stays bare (spec § 5), since braces would make the name
/// section-private (CS0103), and its sections render as bare statement lists.
/// </remarks>
internal static class SwitchStatementVisitor
{
    public static Doc Build(
        SwitchStatementSyntax @switch)
        => new DocConcat(
            [
                new DocText("switch "),
                // `switch (a, b)`: the parentheses are the tuple's own.
                @switch
                    .OpenParenToken
                    .IsKind(SyntaxKind.None)
                    ? ConditionDoc.Content(@switch.Expression)
                    : ConditionDoc.Build(
                        @switch.OpenParenToken,
                        @switch.Expression),
                // The comment at the end of the `switch (...)` line stays there (spec § 5).
                CommentVisitor.BuildSameLineTrailing(
                    @switch
                        .OpenBraceToken
                        .GetPreviousToken()),
                DocLine.Hard,
                // A comment on a line of its own above the `{` stays above it.
                CommentVisitor.BuildLeading(@switch.OpenBraceToken),
                BuildBody(@switch),
            ]);

    private static DocConcat BuildBody(
        SwitchStatementSyntax @switch)
        => new DocConcat(
            [
                new DocText("{"),
                // The comment at the end of the `{` line stays there (spec § 5).
                CommentVisitor.BuildSameLineTrailing(@switch.OpenBraceToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            BuildSectionList(@switch.Sections),
                            // A comment on a line of its own below the last section stays
                            // there, at the labels' indent.
                            CommentVisitor.BuildLeadingAsPreceding(
                                @switch.CloseBraceToken),
                        ])),
                DocLine.Hard,
                new DocText("}"),
            ]);

    private static DocConcat BuildSectionList(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        List<Doc> docList
            = new(sections.Count);

        foreach (var section in sections)
        {
            docList.Add(
                BuildSection(section));
        }

        return new DocConcat(docList);
    }

    private static DocConcat BuildSection(
        SwitchSectionSyntax section)
    {
        List<Doc> docList
            = new(
                section
                    .Labels
                    .Count
                    + 1);

        foreach (var label in section.Labels)
        {
            docList.Add(DocLine.Hard);

            docList.Add(
                CommentVisitor.BuildLeading(label));

            docList.Add(
                LabelDoc(label));

            // The comment at the end of the label's line stays there (spec § 5).
            docList.Add(
                CommentVisitor.BuildSameLineTrailing(label.ColonToken));
        }

        docList.Add(
            BuildSectionBody(section));

        return new DocConcat(docList);
    }

    // A `case` label's pattern breaks as a pattern does anywhere, its items and combinator
    // lines one level in from `case`; a property pattern's block is indented that level too
    // so its braces stand apart from the section's (spec § 3). A constant or `default` label
    // is one text.
    private static Doc LabelDoc(
        SwitchLabelSyntax label)
    {
        if (label is not CasePatternSwitchLabelSyntax casePattern)
        {
            return new DocText(
                NormalizedText.SafeFlatText(label));
        }

        DocText @case
            = new("case ");

        var pattern
            = PatternVisitor.HasAPropertyBlock(casePattern.Pattern)
            ? new DocIndent(
                1,
                PatternVisitor.Build(
                    casePattern.Pattern,
                    continuationIndent: 0))
            : PatternVisitor.Build(casePattern.Pattern);

        DocText colon
            = new(":");

        if (casePattern.WhenClause is not { } whenClause)
        {
            return new DocConcat(
                [
                    @case,
                    pattern,
                    colon,
                ]);
        }

        // After a pattern broken over lines the clause takes a line of its own at the item
        // level, as it does after a one-line pattern when its condition is deeper than a
        // pair (spec § 3).
        if (!DocShape.IsMultiLine(pattern)
            && WhenClauseDoc.StaysOnThePatternLine(whenClause))
        {
            return new DocConcat(
                [
                    @case,
                    pattern,
                    WhenClauseDoc.OnThePatternLineWhileItFits(
                        whenClause,
                        belowIt: colon,
                        besideIt: colon),
                ]);
        }

        return new DocConcat(
            [
                @case,
                pattern,
                WhenClauseDoc.OnItsOwnLine(
                    whenClause,
                    colon),
            ]);
    }

    private static Doc BuildSectionBody(
        SwitchSectionSyntax section)
    {
        if (IsBracedBody(section))
        {
            var block
                = (BlockSyntax)section.Statements[0];

            // The comment at the end of the section's `}` line stays there.
            return new DocConcat(
                [
                    BlockVisitor.Build(block),
                    CommentVisitor.BuildSameLineTrailing(block.CloseBraceToken),
                ]);
        }

        // A section CaseBodyBraceRewriter left bare: its switch shares a name across sections.
        return BlockVisitor.BuildBareStatementList(section.Statements);
    }

    private static bool IsBracedBody(
        SwitchSectionSyntax section)
        => section
            .Statements
            .Count
        == 1
        && section.Statements[0] is BlockSyntax;
}
