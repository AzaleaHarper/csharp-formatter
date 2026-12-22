using Csf.Domain;

namespace Csf.Layout;

/// <summary>
/// Collapses adjacent <see cref="DocBlankLine"/>s in the Doc IR so that no two consecutive
/// blank lines reach the renderer (spec § 8).
/// </summary>
/// <remarks>
/// Every subtree the walk does not change is reused rather than rebuilt: the IR is
/// immutable, so a shared subtree renders identically and the common case, where nothing
/// collapses, costs no structural copy.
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
                docGroup.Inner),
            DocIfBreak docIfBreak => NormalizeIfBreak(
                docIfBreak),
            DocIndent docIndent => WithInner(
                docIndent,
                docIndent.Inner),
            DocOutdent docOutdent => WithInner(
                docOutdent,
                docOutdent.Inner),
            DocAlign docAlign => WithInner(
                docAlign,
                docAlign.Inner),
            DocFirstFit docFirstFit => NormalizeFirstFit(
                docFirstFit),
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
            var index = 0;
            index
                < concat
                    .Items
                    .Count;
            index++)
        {
            var original
                = concat.Items[index];

            var doc
                = Normalize(
                    original);

            var dropped
                = IsBlank(
                    doc)
                && previousWasBlank;

            if (IsBlank(
                doc))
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

            // The list is created only once a child changes, so an untouched concat
            // costs no copy.
            if (items is null
                && (dropped
                    || !ReferenceEquals(
                        doc,
                        original)))
            {
                items
                    = new List<Doc>(
                        concat
                            .Items
                            .Count);

                for (
                    var copied = 0;
                    copied < index;
                    copied++)
                {
                    items
                        .Add(
                            concat.Items[copied]);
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

    // DocEmpty renders nothing, so it must not reset the blank flag:
    // `[DocBlankLine, DocEmpty, DocBlankLine]` still collapses.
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
                Inner = doc,
            };
    }

    private static DocIfBreak NormalizeIfBreak(
        DocIfBreak docIfBreak)
    {
        var whenBroken
            = Normalize(
                docIfBreak.WhenBroken);

        var whenFlat
            = Normalize(
                docIfBreak.WhenFlat);

        if (ReferenceEquals(
            whenBroken,
            docIfBreak.WhenBroken)
            && ReferenceEquals(
                whenFlat,
                docIfBreak.WhenFlat))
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
                Inner = doc,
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
                Inner = doc,
            };
    }

    private static DocAlign WithInner(
        DocAlign docAlign,
        Doc inner)
    {
        var doc
            = Normalize(
                inner);

        return ReferenceEquals(
            doc,
            inner)
            ? docAlign
            : docAlign with
            {
                Inner = doc,
            };
    }

    private static DocFirstFit NormalizeFirstFit(
        DocFirstFit docFirstFit)
    {
        var preferred
            = Normalize(
                docFirstFit.Preferred);

        var fallback
            = Normalize(
                docFirstFit.Fallback);

        return ReferenceEquals(
            preferred,
            docFirstFit.Preferred)
            && ReferenceEquals(
                fallback,
                docFirstFit.Fallback)
            ? docFirstFit
            : new DocFirstFit(
                preferred,
                fallback);
    }
}
