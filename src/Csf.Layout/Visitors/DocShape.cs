using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Structural predicates over a built <see cref="Doc"/> tree. Lets a visitor decide
/// layout based on what a child Doc will actually render as — without a width budget
/// or a <c>DocRenderer</c> reference.
/// </summary>
/// <remarks>
/// Plan 4 / Task 24c. The <c>=</c>-newline rule for assignment statements wraps only
/// when the right-hand side is multi-line; <see cref="IsMultiLine"/> answers that by
/// scanning the RHS Doc for a hard line break (or a blank line). A chain, a wrapped
/// binary, a chopped argument list, a ternary, a switch expression, and a braced
/// initializer all emit a <see cref="DocLine"/> with <see cref="LineMode.Hard"/>; a
/// simple identifier / literal / member access does not.
/// </remarks>
internal static class DocShape
{
    /// <summary>
    /// True when <paramref name="doc"/> renders on more than one line — i.e. it
    /// contains a hard line break or a blank line anywhere in its tree.
    /// </summary>
    /// <remarks>
    /// A non-forced <see cref="DocGroup"/> is width-dependent: it renders flat whenever
    /// it fits, which this width-blind probe cannot know. It reports the group's FLAT
    /// projection (a <see cref="DocIfBreak"/> inside resolves to its
    /// <see cref="DocIfBreak.WhenFlat"/> arm) — the common, fits case — so a short
    /// may-break group (issue #297's lambda-argument list) keeps the same answer the
    /// old always-flat rendering gave. A forced group reports its broken content. Like
    /// <see cref="LastLineIndent"/>, it reads a <see cref="DocBreakBeforeTail"/> as its
    /// one-line form and a <see cref="DocFirstLineChoice"/> as its first option, the layouts
    /// they prefer; a <see cref="DocColumnZeroLine"/> is a line break as any other. Read as
    /// nothing, a local whose <c>=</c> went with its name into a
    /// <see cref="DocBreakBeforeTail"/> lost the blank line after it at the top level
    /// (2026-12-13).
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
    /// The indent, in levels relative to <paramref name="doc"/>'s own base, of the line
    /// the doc ends on; <c>null</c> when it ends on the line it starts on. Something
    /// written straight after the doc lands on that line, so a continuation of it can be
    /// indented from there rather than from the doc's base: <c>node</c> /
    /// <c>    .Kind is A</c> ends one level in, so the pattern after <c>is</c> starts on a
    /// line one level in.
    /// </summary>
    /// <remarks>
    /// Width-blind like <see cref="IsMultiLine(Doc)"/>, with the same reading of a group:
    /// a non-forced <see cref="DocGroup"/> as its flat projection, a forced one as its
    /// broken content. A chopped chain link or a chain call's argument starts its line
    /// with a literal <see cref="ChainChop.ChainDotIndent"/>-space prefix instead of a
    /// <see cref="DocIndent"/> (<see cref="ChainChop"/>, <see cref="ConditionalAccessVisitor"/>,
    /// <see cref="ArgumentListVisitor"/>), so the spaces a line starts with count too, a
    /// level per prefix. A blank line or a column-zero line counts as a break at the
    /// indent in effect; the hard line that follows it in practice sets the real one.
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
        var indentUnit
            = SemanticContext.IndentUnit;

        return lastLineProbe
            .LineIndent is { } lineIndent
            ? lineIndent
                + lastLineProbe
                    .LeadingTabs
                + lastLineProbe
                    .LeadingSpaces
                    / (indentUnit == "\t"
                        ? 4
                        : indentUnit
                            .Length)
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
                    // Spaces and tabs before the line's first visible character, across as
                    // many text nodes as they span (an argument's prefix is its own node).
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
                        new DocText(
                            " "),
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
