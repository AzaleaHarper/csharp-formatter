using System.Collections.Immutable;

namespace Csf.Razor;

/// <summary>
/// The <c>sort_attributes</c> rewrite: a tag's attributes by name, as named arguments are
/// (csf's spec, section 12).
/// </summary>
internal static class AttributeOrder
{
    public const string RuleId
        = "sort_attributes";

    // Attributes of ASP.NET Core's tag helpers that are given a whole dictionary, and how the
    // names of those that add one entry to it start. In written order the later one wins, and
    // a link gets its query in that order.
    private static readonly ImmutableArray<(string Whole, string Entry)>
        Dictionaries
            =
            [
                ("asp-all-route-data",
                 "asp-route-"),
                ("params",
                 "param-"),
            ];

    /// <summary>
    /// Left as written: with something among them that has no name, C# or a comment; with a
    /// name twice, where the first wins; with a value that may change what another reads; with
    /// one without quotes that may go on in what stands behind it; and with <c>Html.Raw</c>,
    /// which may write a quote that ends its value.
    /// The attributes that fill one dictionary stand together in the order they are written.
    /// </summary>
    public static ImmutableArray<ViewAttribute> Sorted(
        ElementNode element)
    {
        var attributes
            = element.Attributes;

        var isKept
            = attributes.Any(
                static attribute => attribute.Name is null
                    || attribute.IsOpen
                    || attribute
                        .Text
                        .Contains(
                            ".Raw(",
                            StringComparison.Ordinal)
                    || TakesAnObject(attribute.Name))
            || attributes
                .DistinctBy(
                    static attribute => attribute.Name,
                    StringComparer.OrdinalIgnoreCase)
                .Count()
                < attributes.Length
            || OneChangesAnother(attributes);

        var sorted
            = isKept
            ? attributes
            : [
                ..attributes.OrderBy(
                    attribute => DictionaryOf(
                        attributes,
                        attribute.Name!)
                        ?? attribute.Name,
                    StringComparer.OrdinalIgnoreCase),
            ];

        if (isKept
            || element.TagEnd != "/>"
            || sorted is not [
                ..,
                var last,
            ])
        {
            return sorted;
        }

        if (last.BeforeSlash is not { } inFront)
        {
            return attributes;
        }

        // The one that comes to stand in front of the `/>` needs its quotes.
        sorted
            = sorted.SetItem(
                sorted.Length - 1,
                last with
                {
                    Text = inFront,
                });

        return TagEnds.MayTakeTheSlash(sorted)
            ? attributes
            : sorted;
    }

    // Vue and Alpine give an element all the attributes of an object: the later of two wins.
    private static bool TakesAnObject(
        string name)
        => name is ":"
        or "v-bind"
        or "x-bind"
        || name.StartsWith(
            "v-bind.",
            StringComparison.Ordinal);

    // A tag helper that takes one value without an `@` as C# may take any of them so.
    private static bool OneChangesAnother(
        ImmutableArray<ViewAttribute> attributes)
    {
        var least
            = attributes.Any(
                static attribute => attribute.CodeKind
                    == AttributeCode.WritesUnmarked)
            ? AttributeCode.Perhaps
            : AttributeCode.Reads;

        return attributes.Any(
            static attribute => attribute.CodeKind >= AttributeCode.Writes)
            && attributes.Count(
                attribute => attribute.CodeKind >= least)
                > 1;
    }

    // What the names of its entries start with, when another attribute fills it too. By default
    // that is the name of the dictionary's own attribute and a hyphen (`view-data`).
    private static string? DictionaryOf(
        ImmutableArray<ViewAttribute> attributes,
        string name)
    {
        foreach (var (whole, entry) in Dictionaries)
        {
            bool IsOfIt(
                string? other)
                => other!.StartsWith(
                    entry,
                    StringComparison.OrdinalIgnoreCase)
                || other.Equals(
                    whole,
                    StringComparison.OrdinalIgnoreCase);

            if (IsOfIt(name)
                && attributes.Count(
                    attribute => IsOfIt(attribute.Name))
                    > 1)
            {
                return entry;
            }
        }

        // HTML's own.
        if (name.StartsWith(
            "data-",
            StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return attributes
            .Select(static attribute => attribute.Name!)
            .Where(
                whole => name.StartsWith(
                    $"{whole}-",
                    StringComparison.OrdinalIgnoreCase))
            .MinBy(static whole => whole.Length);
    }
}
