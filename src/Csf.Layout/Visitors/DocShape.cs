using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Width-blind structural predicates over a built <see cref="Doc"/> tree, so a visitor
/// can choose a layout from what a child will render as without a renderer or a width
/// budget.
/// </summary>
internal static class DocShape
{
    /// <summary>
    /// Returns true when <paramref name="doc"/> contains a hard line break or a blank
    /// line anywhere in its tree, so it renders on more than one line.
    /// </summary>
    /// <remarks>
    /// Whether a non-forced <see cref="DocGroup"/> breaks depends on the width, which
    /// this probe cannot know, so it reads the group as its flat projection (a
    /// <see cref="DocIfBreak"/> inside resolves to <see cref="DocIfBreak.WhenFlat"/>)
    /// and a forced group as its broken content. A <see cref="DocBreakBeforeTail"/> is
    /// read as its one-line form and a <see cref="DocFirstLineChoice"/> as its first
    /// option, the layouts they prefer; reading either as nothing loses the line
    /// breaks inside them.
    /// </remarks>
    public static bool IsMultiLine(
        Doc doc)
        => IsMultiLine(assumeFlat: false, doc: doc);

    private static bool IsMultiLine(
        bool assumeFlat,
        Doc doc)
        => doc switch
        {
            DocBlankLine
                or DocColumnZeroLine => true,
            DocLine line => line.Mode == LineMode.Hard,
            DocBreakBeforeTail breakBeforeTail =>
                IsMultiLine(
                    assumeFlat,
                    breakBeforeTail.Head)
                || IsMultiLine(
                    assumeFlat,
                    breakBeforeTail.Tail),
            DocFirstLineChoice firstLineChoice => IsMultiLine(
                assumeFlat,
                firstLineChoice.WhenFirstLineFits),
            DocConcat concat =>
                concat
                    .Items
                    .Any(item => IsMultiLine(assumeFlat, item)),
            DocGroup group =>
                group
                    .ShouldBreak
                    ? IsMultiLine(
                        assumeFlat: false,
                        doc: group.Inner)
                    : IsMultiLine(
                        assumeFlat: true,
                        doc: group.Inner),
            DocIfBreak ifBreak =>
                assumeFlat
                    ? IsMultiLine(
                        assumeFlat: true,
                        doc: ifBreak.WhenFlat)
                    : IsMultiLine(
                        assumeFlat: false,
                        doc: ifBreak.WhenBroken)
                        || IsMultiLine(
                            assumeFlat: false,
                            doc: ifBreak.WhenFlat),
            DocIndent indent => IsMultiLine(
                assumeFlat,
                indent.Inner),
            DocOutdent outdent => IsMultiLine(
                assumeFlat,
                outdent.Inner),
            _ => false,
        };

    /// <summary>
    /// Returns the indent, in levels relative to <paramref name="doc"/>'s own base, of
    /// the line the doc ends on, or <c>null</c> when it ends on the line it starts on;
    /// a continuation written straight after the doc can then be indented from that
    /// line rather than from the base.
    /// </summary>
    /// <remarks>
    /// Width-blind, with the same reading of groups as <see cref="IsMultiLine(Doc)"/>.
    /// A chopped chain link or a chain call's argument starts its line with a literal
    /// <see cref="ChainChop.ChainDotIndent"/>-space prefix instead of a
    /// <see cref="DocIndent"/>, so the spaces a line starts with count as levels too.
    /// </remarks>
    public static int? LastLineIndent(
        Doc doc)
    {
        LastLineProbe lastLineProbe
            = new();

        lastLineProbe
            .Visit(
                assumeFlat: false,
                doc: doc,
                indent: 0);

        // A chopped chain link's indent is text in the file's unit: a tab, or the unit's
        // width in spaces, is one level.
        return lastLineProbe
            .LineIndent is { } lineIndent
            ? lineIndent
                + lastLineProbe
                    .LeadingTabs
                + lastLineProbe.LeadingSpaces / SemanticContext.IndentUnitWidth
            : null;
    }

    private sealed class LastLineProbe
    {
        private bool _atLineStart;

        private readonly Dictionary<DocGroupId, bool> _groupIsFlat
            = new();

        public int LeadingSpaces { get; private set; }

        public int LeadingTabs { get; private set; }

        public int? LineIndent { get; private set; }

        public void Visit(
            bool assumeFlat,
            Doc doc,
            int indent)
        {
            switch (doc)
            {
                case DocBlankLine or DocColumnZeroLine or DocLine { Mode: LineMode.Hard, }:
                {
                    LineIndent
                        = indent;

                    LeadingSpaces
                        = 0;

                    LeadingTabs
                        = 0;

                    _atLineStart
                        = true;

                    return;
                }
                case DocText text when _atLineStart:
                {
                    // Accumulated across text nodes: an argument's indent prefix is a node
                    // of its own.
                    var blank
                        = text
                            .Value
                            .Length
                            - text
                                .Value
                                .TrimStart(
                                    ' ',
                                    '\t')
                                .Length;

                    LeadingTabs
                        += text
                            .Value
                            .Take(
                                blank)
                            .Count(character => character == '\t');

                    LeadingSpaces
                        += text
                            .Value
                            .Take(
                                blank)
                            .Count(character => character == ' ');

                    _atLineStart
                        = blank == text.Value.Length;

                    return;
                }
                case DocConcat concat:
                {
                    foreach (var item in concat
                            .Items)
                    {
                        Visit(
                            assumeFlat,
                            item,
                            indent);
                    }

                    return;
                }
                case DocGroup group:
                {
                    if (group
                            .Id is { } id)
                    {
                        _groupIsFlat[id]
                            = !group
                                .ShouldBreak;
                    }

                    Visit(
                        assumeFlat: !group
                            .ShouldBreak,
                        doc: group.Inner,
                        indent: indent);

                    return;
                }
                case DocBreakBeforeTail breakBeforeTail:
                {
                    // Read as its one-line form, the layout it prefers.
                    Visit(
                        assumeFlat,
                        breakBeforeTail.Head,
                        indent);

                    Visit(
                        assumeFlat,
                        DocText.Space,
                        indent);

                    Visit(
                        assumeFlat,
                        breakBeforeTail.Tail,
                        indent);

                    return;
                }
                case DocFirstLineChoice firstLineChoice:
                {
                    // Read as its first option, the layout it prefers, as a group is read
                    // as its flat form.
                    Visit(
                        assumeFlat,
                        firstLineChoice.WhenFirstLineFits,
                        indent);

                    return;
                }
                case DocIfBreak ifBreak:
                {
                    // A named group is read as any group is: flat unless forced.
                    var takesFlat
                        = ifBreak
                            .GroupId is { } groupId
                            ? !_groupIsFlat
                                .TryGetValue(
                                    groupId,
                                    out var groupFlat)
                                || groupFlat
                            : assumeFlat;

                    Visit(
                        assumeFlat,
                        takesFlat
                            ? ifBreak
                                .WhenFlat
                            : ifBreak
                                .WhenBroken,
                        indent);

                    return;
                }
                case DocIndent docIndent:
                {
                    Visit(
                        assumeFlat,
                        docIndent.Inner,
                        indent + docIndent.Levels);

                    return;
                }
                case DocOutdent docOutdent:
                {
                    Visit(
                        assumeFlat,
                        docOutdent.Inner,
                        indent - docOutdent.Levels);

                    return;
                }
            }
        }
    }
}
