using Csf.Domain;

namespace Csf.Layout;

/// <summary>
/// Final pass over the Doc IR before rendering — enforces the blank-line rules from
/// spec § 4.8: max one consecutive blank line anywhere; bare members stack with no
/// blank between them; members with bodies/initializers get one blank line below;
/// control-transfer statements get one blank line around them.
/// </summary>
/// <remarks>
/// Plan 2 / Task 23. Visitors emit per-context blank lines directly via
/// <see cref="DocBlankLine"/> / <see cref="Csf.Layout.Visitors.LayoutConstants.BlankLine"/>;
/// this normalizer collapses any adjacent <see cref="DocBlankLine"/>s in a
/// <see cref="DocConcat"/> down to a single one, implementing the "max one blank
/// anywhere" rule at the IR level. The visitor-emitted "blank below this member"
/// rules (<c>TypeVisitor.PrecedingMemberRequiresBlankLine</c>,
/// <c>BlockVisitor.BoundaryRequiresBlankLine</c>) already match the spec — this pass
/// is purely about collapsing duplicate emissions.
/// <para>
/// The renderer also keeps a text-level <c>CollapseExcessBlankLines</c> safety net for
/// any cases where the IR walk can't see across nested structures.
/// </para>
/// </remarks>
public static class BlankLineNormalizer
{
    public static Doc Normalize(
        Doc doc)
        => doc switch
        {
            DocConcat docConcat => NormalizeConcat(
                docConcat),
            DocGroup docGroup => docGroup with
            {
                Inner = Normalize(
                    docGroup
                        .Inner)
            },
            DocIfBreak docIfBreak => docIfBreak with
            {
                WhenBroken = Normalize(
                    docIfBreak
                        .WhenBroken),
                WhenFlat = Normalize(
                    docIfBreak
                        .WhenFlat),
            },
            DocIndent docIndent => docIndent with
            {
                Inner = Normalize(
                    docIndent
                        .Inner)
            },
            DocOutdent docOutdent => docOutdent with
            {
                Inner = Normalize(
                    docOutdent
                        .Inner)
            },
            _ => doc,
        };

    private static DocConcat NormalizeConcat(
        DocConcat concat)
    {
        var items = new List<Doc>(
            concat
                .Items
                .Count);

        var previousWasBlank = false;

        foreach (var item in concat.Items)
        {
            var doc = Normalize(
                item);

            if (IsBlank(doc))
            {
                if (previousWasBlank)
                {
                    continue;
                }

                previousWasBlank = true;
            }
            else if (!IsNoOp(
                doc))
            {
                previousWasBlank = false;
            }

            items
                .Add(
                    doc);
        }

        return new DocConcat(
            items);
    }

    private static bool IsBlank(
        Doc doc)
        => doc is DocBlankLine;

    // DocEmpty contributes nothing to output, so it doesn't reset the "previous was
    // blank" flag — `[DocBlankLine, DocEmpty, DocBlankLine]` should still collapse.
    private static bool IsNoOp(
        Doc doc)
        => doc is DocEmpty;
}
