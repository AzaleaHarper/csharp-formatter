using Csf.Domain;
using Microsoft.CodeAnalysis;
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
                new DocText(
                    "switch "),
                ConditionDoc
                    .Build(
                        @switch
                            .OpenParenToken,
                        @switch
                            .Expression),
                BuildBody(
                    @switch
                        .Sections),
            ]);

    private static DocConcat BuildBody(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        if (sections.Count == 0)
        {
            return BuildEmptyBody();
        }

        return BuildPopulatedBody(
            sections);
    }

    private static DocConcat BuildEmptyBody()
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "{"),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildPopulatedBody(
        SyntaxList<SwitchSectionSyntax> sections)
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildSectionList(
                        sections)),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildSectionList(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        List<Doc> docList
            = new(
                sections
                    .Count);

        foreach (var section in sections)
        {
            docList
                .Add(
                    BuildSection(
                        section));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildSection(
        SwitchSectionSyntax section)
    {
        List<Doc> docList
            = new(
                section.Labels.Count + 1);

        foreach (var label in section
            .Labels)
        {
            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            label));

            docList
                .Add(
                    LabelDoc(
                        label));
        }

        docList
            .Add(
                BuildSectionBody(
                    section));

        return new DocConcat(
            docList);
    }

    // A `case` label's pattern breaks as a pattern does anywhere, its lines one level in
    // from `case` so its braces stand apart from the section's; a `when` clause follows the
    // rule a switch arm's does (spec § 3). A constant or `default` label is one text.
    private static Doc LabelDoc(
        SwitchLabelSyntax label)
    {
        if (label is not CasePatternSwitchLabelSyntax casePattern)
        {
            return new DocText(
                NormalizedText
                    .SafeFlatText(
                        label));
        }

        DocText @case
            = new(
                "case ");

        DocIndent pattern
            = new(
                1,
                PatternVisitor
                    .Build(
                        casePattern
                            .Pattern,
                        startLineIndent: -1));

        DocText colon
            = new(
                ":");

        if (casePattern
                .WhenClause is not { } whenClause)
        {
            return new DocConcat(
                [
                    @case,
                    pattern,
                    colon,
                ]);
        }

        if (WhenClauseDoc
            .StaysOnThePatternLine(
                whenClause))
        {
            return new DocConcat(
                [
                    @case,
                    pattern,
                    WhenClauseDoc
                        .OnThePatternLine(
                            whenClause),
                    colon,
                ]);
        }

        return new DocConcat(
            [
                @case,
                pattern,
                WhenClauseDoc
                    .OnItsOwnLine(
                        whenClause,
                        colon),
            ]);
    }

    private static Doc BuildSectionBody(
        SwitchSectionSyntax section)
    {
        if (IsBracedBody(
            section))
        {
            return BlockVisitor
                .Build(
                    (BlockSyntax)section
                        .Statements[0]);
        }

        // A section CaseBodyBraceRewriter left bare: its switch shares a name across sections.
        return BlockVisitor
            .BuildBareStatementList(
                section
                    .Statements);
    }

    private static bool IsBracedBody(
        SwitchSectionSyntax section)
        => section.Statements.Count == 1
            && section.Statements[0] is BlockSyntax;
}
