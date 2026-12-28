using System.Collections.Immutable;

namespace Csf.Razor;

/// <summary>
/// The order of the directives a view starts with (csf's spec, section 13): what the page is,
/// what it uses, its model, and last the tag helpers, which act on the ones before them and
/// keep their order.
/// </summary>
internal static class DirectiveOrder
{
    private static readonly ImmutableArray<string> Kinds
        =
        [
            "page",
            "namespace",
            "attribute",
            "layout",
            "inherits",
            "implements",
            "typeparam",
            "using",
            "inject",
            "model",
            "addTagHelper",
            "removeTagHelper",
            "tagHelperPrefix",
        ];

    /// <summary>
    /// The page with its first run of directives in order. A blank line in front of the first
    /// output is output itself, so the groups are only parted where the file has one.
    /// </summary>
    public static ViewContent Sorted(
        ViewContent page,
        bool sortSystemFirst)
    {
        var start
            = page
                .Items
                .TakeWhile(
                    static item => item.Node is CommentNode
                    {
                        IsHtml: false,
                    })
                .Count();

        // A comment right above the first directive is about that directive.
        if (start > 0
            && start
                < page
                    .Items
                    .Length
            && page
                .Items[start]
                .Before
                .LineBreaks
                < 2)
        {
            return page;
        }

        var end
            = start;

        while (end
            < page
                .Items
                .Length
            && page
                .Items[end]
                .Node is DirectiveNode directive
            && Kinds.Contains(directive.Name))
        {
            end++;
        }

        var isACommentAboutOne
            = end
            < page
                .Items
                .Length
            && page
                .Items[end]
                .Node is CommentNode
            && (page
                .Items[end]
                .Before
                .LineBreaks
                == 0
                || page
                    .Items
                    .Skip(end)
                    .SkipWhile(static item => item.Node is CommentNode)
                    .FirstOrDefault()
                    .Node is DirectiveNode);

        if (end - start
            == 0
            || isACommentAboutOne
            || InjectsANameTwice(page.Items[start..end]))
        {
            return page;
        }

        var behind
            = end
            < page
                .Items
                .Length
            ? page
                .Items[end]
                .Before
            : page.Trailing;

        var isBlankLineThere
            = behind.HasBlankLine
            || page
                .Items[start]
                .Before
                .IsOutput
            || page
                .Items[
                    (start + 1)..end]
                .Any(
                    static item => item
                        .Before
                        .IsOutput);

        Gap blankLine
            = new(
                IsOutput: true,
                IsThere: true,
                LineBreaks: 2);

        Gap lineBreak
            = new(
                IsOutput: false,
                IsThere: true,
                LineBreaks: 1);

        var directives
            = page
                .Items[start..end]
                .Select(static item => (DirectiveNode)item.Node)
                .OrderBy(
                    static directive => Kinds.IndexOf(
                        directive.Name) is var kind
                        && kind
                            > Kinds.IndexOf("model")
                        ? int.MaxValue
                        : kind)
                .ThenBy(
                    directive => IsSystemUsing(directive)
                        && sortSystemFirst
                        ? 0
                        : 1)
                .ThenBy(UsingKind)
                .ThenBy(
                    SortKey,
                    StringComparer.Ordinal)
                .ToList();

        var items
            = page
                .Items
                .ToBuilder();

        for (var index = 0;
             index < directives.Count;
             index++)
        {
            var isNewGroup
                = index > 0
                && GroupOf(directives[index])
                    != GroupOf(
                        directives[
                            index - 1]);

            var before
                = index == 0
                ? start == 0
                    ? Gap.None
                    : page
                        .Items[start]
                        .Before
                : isNewGroup && isBlankLineThere
                    ? blankLine
                    : lineBreak;

            items[
                start + index]
                = new ViewItem(
                    before,
                    directives[index]);
        }

        if (!isBlankLineThere)
        {
            return page with
            {
                Items = items.ToImmutable(),
            };
        }

        if (end < items.Count)
        {
            items[end]
                = items[end] with
                {
                    Before = blankLine,
                };
        }

        return page with
        {
            Items = items.ToImmutable(),
        };
    }

    // The last `@inject` of a name is the one the view gets.
    private static bool InjectsANameTwice(
        ImmutableArray<ViewItem> items)
    {
        var names
            = items
                .Select(static item => (DirectiveNode)item.Node)
                .Where(
                    static directive => directive.Name == "inject")
                .Select(
                    static directive => directive
                        .Text
                        .Split(' ')[^1])
                .ToList();

        return names
            .Distinct(StringComparer.Ordinal)
            .Count()
            < names.Count;
    }

    private static bool IsSystemUsing(
        DirectiveNode directive)
        => directive.Name == "using"
        && UsingKind(directive)
            == 0
        && (UsingText(directive)
            == "System"
            || UsingText(directive)
                .StartsWith(
                    "System.",
                    StringComparison.Ordinal));

    // As in a `.cs` file: plain, static, alias.
    private static int UsingKind(
        DirectiveNode directive)
        => directive.Name != "using"
        ? 0
        : UsingText(directive)
            .StartsWith(
                "static ",
                StringComparison.Ordinal)
            ? 1
            : UsingText(directive)
                .Contains(
                    '=',
                    StringComparison.Ordinal)
                ? 2
                : 0;

    // The sort is stable: what is not sorted by name keeps its order.
    private static string SortKey(
        DirectiveNode directive)
        => directive.Name switch
        {
            "inject" => directive.Text,
            "using" => UsingText(directive),
            _ => "",
        };

    private static string UsingText(
        DirectiveNode directive)
        => directive
            .Text[
                "@using".Length..]
            .Trim(
                ' ',
                ';');

    private static string GroupOf(
        DirectiveNode directive)
        => directive
            .Name
            .Contains(
                "agHelper",
                StringComparison.Ordinal)
        ? "tag helpers"
        : directive.Name;
}
