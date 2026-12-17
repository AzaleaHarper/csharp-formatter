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
                    $"switch ({NormalizedText
                        .SafeFlatText(
                            @switch.Expression)}"),
                CommentVisitor
                    .OwnedTrailingComment(
                        @switch.Expression),
                new DocText(
                    ")"),
                BuildBody(
                    @switch.Sections),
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
                sections.Count);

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

    /// <summary>
    /// A <c>case pattern when condition:</c> label stays on one line while it fits; otherwise
    /// its when clause is laid out as a switch arm's is (<see cref="WhenClauseLayout"/>).
    /// </summary>
    private static Doc LabelDoc(
        SwitchLabelSyntax label)
        => label is CasePatternSwitchLabelSyntax
        {
            WhenClause: { } whenClause
        } casePattern
            ? FlatWhileItFits
                .Build(
                    label,
                    new DocText(
                        LabelText(
                            label)),
                    () =>
                        new DocConcat(
                            [
                                new DocText(
                                    $"case {NormalizedText.SafeFlatText(casePattern.Pattern)}"),
                                WhenClauseLayout
                                    .Build(
                                        new DocText(
                                            ":"),
                                        () => new DocText(":"),
                                        whenClause),
                            ]))
            : new DocText(
                LabelText(
                    label));

    private static string LabelText(
        SwitchLabelSyntax label)
        => NormalizedText
            .SafeFlatText(
                label);

    private static Doc BuildSectionBody(
        SwitchSectionSyntax section)
    {
        if (IsBracedBody(section))
        {
            return BlockVisitor
                .Build(
                    (BlockSyntax)section
                        .Statements[0]);
        }

        // A section CaseBodyBraceRewriter left bare: its switch shares a name across sections.
        return BlockVisitor
            .BuildBareStatementList(
                section.Statements);
    }

    private static bool IsBracedBody(
        SwitchSectionSyntax section)
        => section.Statements.Count == 1
            && section.Statements[0] is BlockSyntax;
}
