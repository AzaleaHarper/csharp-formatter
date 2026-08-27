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
/// <para>
/// The walk reuses — rather than rebuilds — every subtree it does not actually
/// change: a node whose normalized children are reference-identical to its current
/// children is returned unchanged. The Doc IR is immutable, so sharing an unchanged
/// subtree renders byte-identically while avoiding a full structural copy of the
/// tree (the common case, where nothing collapses).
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
            DocGroup docGroup => WithInner(
                docGroup,
                docGroup
                    .Inner),
            DocIfBreak docIfBreak => NormalizeIfBreak(
                docIfBreak),
            DocIndent docIndent => WithInner(
                docIndent,
                docIndent
                    .Inner),
            DocOutdent docOutdent => WithInner(
                docOutdent,
                docOutdent
                    .Inner),
            _ => doc,
        };

    private static DocConcat NormalizeConcat(
        DocConcat concat)
    {
        List<Doc>? items
            = null;

        var previousWasBlank
            = false;

        for (
            var index
                = 0;
            index < concat.Items.Count;
            index++)
        {
            var original
                = concat
                    .Items[index];

            var doc
                = Normalize(
                    original);

            var dropped
                = IsBlank(
                    doc)
                    && previousWasBlank;

            if (IsBlank(doc))
            {
                previousWasBlank
                    = true;
            }
            else if (!IsNoOp(
                doc))
            {
                previousWasBlank
                    = false;
            }

            // Lazily branch to a new list only once a child is actually rewritten
            // or dropped — an untouched DocConcat is returned as-is.
            if (items is null
                && (dropped || !ReferenceEquals(doc, original)))
            {
                items
                    = new List<Doc>(
                        concat
                            .Items
                            .Count);

                for (
                    var copied
                        = 0;
                    copied < index;
                    copied++)
                {
                    items
                        .Add(
                            concat
                                .Items[copied]);
                }
            }

            if (items is null)
            {
                continue;
            }

            if (dropped)
            {
                continue;
            }

            items
                .Add(
                    doc);
        }

        return items is null
            ? concat
            : new DocConcat(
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

    private static DocGroup WithInner(
        DocGroup docGroup,
        Doc inner)
    {
        var doc
            = Normalize(
                inner);

        return ReferenceEquals(
            doc,
            inner)
            ? docGroup
            : docGroup with
            {
                Inner = doc
            };
    }

    private static DocIfBreak NormalizeIfBreak(
        DocIfBreak docIfBreak)
    {
        var whenBroken
            = Normalize(
                docIfBreak
                    .WhenBroken);

        var whenFlat
            = Normalize(
                docIfBreak
                    .WhenFlat);

        if (ReferenceEquals(whenBroken, docIfBreak.WhenBroken)
            && ReferenceEquals(whenFlat, docIfBreak.WhenFlat))
        {
            return docIfBreak;
        }

        return docIfBreak with
        {
            WhenBroken = whenBroken,
            WhenFlat = whenFlat,
        };
    }

    private static DocIndent WithInner(
        DocIndent docIndent,
        Doc inner)
    {
        var doc
            = Normalize(
                inner);

        return ReferenceEquals(
            doc,
            inner)
            ? docIndent
            : docIndent with
            {
                Inner = doc
            };
    }

    private static DocOutdent WithInner(
        DocOutdent docOutdent,
        Doc inner)
    {
        var doc
            = Normalize(
                inner);

        return ReferenceEquals(
            doc,
            inner)
            ? docOutdent
            : docOutdent with
            {
                Inner = doc
            };
    }
}
