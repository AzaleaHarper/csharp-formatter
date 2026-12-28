using System.Buffers;

namespace Csf.ProjectFiles;

/// <summary>
/// The <c>sort_references</c> rewrite: the package references, project references or package
/// versions of a plain item group by name.
/// </summary>
/// <remarks>
/// MSBuild adds items in the order it reads them, so an entry may only move where nothing can
/// tell: the group stands in the project itself, holds one of these kinds and nothing else, has
/// no condition and no comment anywhere in it, and each entry includes one name, written out,
/// that no other entry has.
/// </remarks>
internal static class ReferenceOrder
{
    /// <summary>The rule's id, as <c>csf_rule_sort_references</c> spells it.</summary>
    public const string RuleId
        = "sort_references";

    private static readonly SearchValues<char> NotInAName
        = SearchValues.Create("$@%*?;&\n\t");

    /// <summary>By name, upper and lower case and the two slashes alike.</summary>
    public static IComparer<string> Names { get; }
        = Comparer<string>.Create(
            static (left,
                    right) => string.Compare(
                        Comparable(left),
                        Comparable(right),
                        StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether entries of this kind of item may change places.</summary>
    public static bool IsSorted(
        string itemName)
        => itemName is "PackageReference"
        or "PackageVersion"
        or "ProjectReference";

    /// <summary>
    /// Whether an attribute of the group or of an entry makes the place of an entry count:
    /// <c>Update</c> and <c>Remove</c> reach the entries before them, and a condition may.
    /// </summary>
    public static bool MakesTheOrderCount(
        string attributeName)
        => attributeName is "Condition"
        or "Exclude"
        or "Remove"
        or "Update";

    /// <summary>
    /// Whether <paramref name="include"/> is one name, written out: no list, no wildcard, no
    /// property, item or metadata to be put in, no escape.
    /// </summary>
    public static bool IsPlainName(
        string include)
        => include.Length > 0
        && !include
            .AsSpan()
            .ContainsAny(NotInAName)
        && include.Trim() == include;

    /// <summary>Whether <paramref name="value"/> reads the items MSBuild has collected so far.</summary>
    public static bool ReadsItems(
        string value)
        => value.Contains(
            "@(",
            StringComparison.Ordinal)
        || value.Contains(
            "%(",
            StringComparison.Ordinal);

    /// <summary>
    /// The entries of <paramref name="group"/> in their new order, a blank line kept as the
    /// border of what is sorted together; null when the group is not plain or is in order.
    /// </summary>
    public static IReadOnlyList<ElementNode>? Sorted(
        ElementNode group,
        Func<ElementNode, bool> startsAPart,
        string text)
    {
        if (!IsPlain(
            group,
            text))
        {
            return null;
        }

        List<ElementNode> sorted
            = [];

        List<ElementNode> part
            = [];

        var entries
            = group
                .Children
                .OfType<ElementNode>()
                .ToList();

        foreach (var entry in entries)
        {
            if (startsAPart(entry))
            {
                sorted.AddRange(
                    InOrder(part));

                part.Clear();
            }

            part.Add(entry);
        }

        sorted.AddRange(
            InOrder(part));

        return sorted.SequenceEqual(
            entries,
            ReferenceEqualityComparer.Instance)
            ? null
            : sorted;
    }

    private static IEnumerable<ElementNode> InOrder(
        List<ElementNode> part)
        => part.OrderBy(
            NameOf,
            Names);

    private static string NameOf(
        ElementNode entry)
        => entry
            .Attribute("Include")!
            .Value
            .ToString();

    private static bool IsPlain(
        ElementNode group,
        string text)
    {
        var entries
            = group
                .Children
                .OfType<ElementNode>()
                .ToList();

        if (group.Name != "ItemGroup"
            || entries.Count < 2
            || !IsSorted(entries[0].Name)
            || entries.Any(
                entry => entry.Name != entries[0].Name
                    || entry.Attribute("Include") is null
                    || !IsPlainName(
                        NameOf(entry)))
            || ReadsItems(text[group.Start..group.End])
            || !IsQuiet(group))
        {
            return false;
        }

        return entries
            .Select(NameOf)
            .Distinct(NameEquality.Instance)
            .Count()
            == entries.Count;
    }

    // Elements, blanks and values only, and no attribute the order counts for.
    private static bool IsQuiet(
        ElementNode element)
        => element
            .Attributes
            .All(
                static attribute => !MakesTheOrderCount(attribute.Name))
        && element
            .Children
            .All(
                static child => child switch
                {
                    ElementNode inner => IsQuiet(inner),
                    TextNode => true,
                    _ => false,
                });

    private static string Comparable(
        string name)
        => name.Replace(
            '\\',
            '/');

    /// <summary>Whether two names are the same entry, by the comparison of <see cref="Names"/>.</summary>
    public sealed class NameEquality
        : IEqualityComparer<string>
    {
        public static readonly NameEquality Instance
            = new();

        public bool Equals(
            string? x,
            string? y)
            => Names.Compare(
                x,
                y)
            == 0;

        public int GetHashCode(
            string obj)
            => Comparable(obj)
                .GetHashCode(StringComparison.OrdinalIgnoreCase);
    }
}
