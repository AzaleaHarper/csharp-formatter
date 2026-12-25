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
    /// and a forced group as its broken content; a <see cref="DocIfBreak"/> that follows a
    /// named group reads as that group does. A <see cref="DocBreakBeforeTail"/> is
    /// read as its one-line form, the layout it prefers; reading it as nothing loses the
    /// line breaks inside it.
    /// </remarks>
    public static bool IsMultiLine(
        Doc doc)
        => IsMultiLine(
            assumeFlat: false,
            doc: doc);

    private static bool IsMultiLine(
        bool assumeFlat,
        Doc doc)
        => doc switch
        {
            DocBlankLine or DocColumnZeroLine => true,
            DocLine line => line.Mode == LineMode.Hard,
            DocBreakBeforeTail breakBeforeTail => IsMultiLine(
                assumeFlat,
                breakBeforeTail.Head)
                || IsMultiLine(
                    assumeFlat,
                    breakBeforeTail.Tail),
            DocConcat concat => concat
                .Items
                .Any(
                    item => IsMultiLine(
                        assumeFlat,
                        item)),
            DocGroup group => group.ShouldBreak
                ? IsMultiLine(
                    assumeFlat: false,
                    doc: group.Inner)
                : IsMultiLine(
                    assumeFlat: true,
                    doc: group.Inner),
            // One that follows a named group reads as that group does, flat.
            DocIfBreak
            {
                Follows: not null,
            } follower => IsMultiLine(
                assumeFlat,
                follower.WhenFlat),
            DocIfBreak ifBreak => assumeFlat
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
            DocAlign align => IsMultiLine(
                assumeFlat,
                align.Inner),
            DocFirstFit firstFit => IsMultiLine(
                assumeFlat,
                firstFit.Preferred),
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
    /// A chopped chain link or a chain call's argument starts its line with the literal
    /// <see cref="ChainChop.ChainDotIndentText"/> prefix instead of a
    /// <see cref="DocIndent"/>, so the tabs or spaces a line starts with count as levels too.
    /// </remarks>
    public static int? LastLineIndent(
        Doc doc)
    {
        LastLineProbe lastLineProbe
            = new();

        lastLineProbe.Visit(
            assumeFlat: false,
            doc: doc,
            indent: 0);

        // A chopped chain link's indent is literal text: as many spaces as
        // ChainChop.ChainDotIndentText has are one level, and a tab is one level.
        return lastLineProbe.LineIndent is { } lineIndent
            ? lineIndent
                + lastLineProbe.LeadingTabs
                + lastLineProbe.LeadingSpaces
                    / ChainChop.ChainDotIndentText
                        .Length
            : null;
    }

    private sealed class LastLineProbe
    {
        private bool _atLineStart;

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
                case DocBlankLine
                    or DocColumnZeroLine
                    or DocLine
                    {
                        Mode: LineMode.Hard,
                    }:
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
                            .Take(blank)
                            .Count(
                                character => character == '\t');

                    LeadingSpaces
                        += text
                            .Value
                            .Take(blank)
                            .Count(
                                character => character == ' ');

                    _atLineStart
                        = blank
                        == text
                            .Value
                            .Length;

                    return;
                }
                case DocConcat concat:
                {
                    foreach (var item in concat.Items)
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
                    Visit(
                        assumeFlat: !group.ShouldBreak,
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
                case DocIfBreak ifBreak:
                {
                    Visit(
                        assumeFlat,
                        assumeFlat || ifBreak.Follows is not null
                            ? ifBreak.WhenFlat
                            : ifBreak.WhenBroken,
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
                case DocAlign docAlign:
                {
                    // An aligned line sits a column or more past its level's indent, short
                    // of the next level for a list opened at the start of a line: it counts
                    // at the level it is aligned from.
                    Visit(
                        assumeFlat,
                        docAlign.Inner,
                        indent);

                    return;
                }
                case DocFirstFit docFirstFit:
                {
                    // Read as the form it prefers, as the probe reads a group.
                    Visit(
                        assumeFlat,
                        docFirstFit.Preferred,
                        indent);

                    return;
                }
            }
        }
    }
}
