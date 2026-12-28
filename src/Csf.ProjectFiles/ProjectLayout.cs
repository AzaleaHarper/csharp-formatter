using System.Text;

namespace Csf.ProjectFiles;

/// <summary>
/// Writes a project file in csf's layout (spec § 16): one element to a line, two spaces a
/// level, the attributes of a tag on its line however long it gets, <c>/&gt;</c> tight behind
/// the last one, and a blank line between two groups. A value, a comment, an attribute's value
/// and everything in an element with <c>xml:space="preserve"</c> are copied as written.
/// </summary>
internal sealed class ProjectLayout
{
    private const int IndentWidth
        = 2;

    private readonly StringBuilder _output;

    private readonly bool _sortReferences;

    private readonly string _text;

    private ProjectLayout(
        string text,
        bool sortReferences)
    {
        _text
            = text;

        _sortReferences
            = sortReferences;

        _output
            = new StringBuilder(
                text.Length
                    + text.Length / 8);
    }

    /// <summary>The laid out text of a file whose root element is of kind <paramref name="rootKind"/>.</summary>
    public static string Of(
        IReadOnlyList<ProjectNode> nodes,
        ElementKind rootKind,
        bool sortReferences,
        string text)
    {
        ProjectLayout layout
            = new(
                text,
                sortReferences);

        layout.WriteNodes(
            depth: 0,
            isInAnElement: false,
            kindOf: _ => rootKind,
            nodes: nodes);

        layout
            ._output
            .Append('\n');

        return layout
            ._output
            .ToString();
    }

    // What stands beside each other in an element, or outside the root: each on its own line but
    // a comment behind something on the same line, which is about that and stays there.
    private void WriteNodes(
        int depth,
        bool isInAnElement,
        Func<ElementNode, ElementKind> kindOf,
        IReadOnlyList<ProjectNode> nodes)
    {
        var places
            = Places(
                isInAnElement,
                kindOf,
                nodes);

        for (var index = 0;
             index < places.Count;
             index++)
        {
            var (node,
                 staysOnTheLine,
                 blankAbove)
                = places[index];

            if (staysOnTheLine)
            {
                _output.Append(' ');
            }
            else if (index > 0
                || isInAnElement)
            {
                _output
                    .Append(
                        blankAbove
                            ? "\n\n"
                            : "\n")
                    .Append(
                        ' ',
                        depth * IndentWidth);
            }

            if (node is ElementNode element)
            {
                WriteElement(
                    depth,
                    element,
                    kindOf(element));
            }
            else
            {
                _output.Append(
                    _text,
                    node.Start,
                    node.End - node.Start);
            }
        }
    }

    private void WriteElement(
        int depth,
        ElementNode element,
        ElementKind kind)
    {
        _output
            .Append('<')
            .Append(element.Name);

        foreach (var attribute in element.Attributes)
        {
            _output
                .Append(' ')
                .Append(attribute.Name)
                .Append('=')
                .Append(attribute.QuotedValue);
        }

        if (element.ClosesItself)
        {
            _output.Append("/>");

            return;
        }

        _output.Append('>');

        if (IsCopied(
            element,
            kind))
        {
            _output.Append(
                _text,
                element.ContentStart,
                element.ContentEnd - element.ContentStart);
        }
        else if (element
            .Children
            .Any(static child => child is not TextNode))
        {
            WriteNodes(
                depth: depth + 1,
                isInAnElement: true,
                kindOf: child => ProjectSchema.KindOf(
                    child.Name,
                    kind),
                nodes: InOrder(
                    depth,
                    element,
                    kind));

            _output
                .Append('\n')
                .Append(
                    ' ',
                    depth * IndentWidth);
        }

        _output
            .Append("</")
            .Append(element.Name)
            .Append('>');
    }

    /// <summary>Whether everything between the element's tags is copied as written.</summary>
    private static bool IsCopied(
        ElementNode element,
        ElementKind kind)
        => kind == ElementKind.Value
        || element.Attribute("xml:space") is not null
        || element
            .Children
            .Any(
                static child => child is TextNode
                {
                    IsBlank: false,
                }
                    or VerbatimNode
                    {
                        Kind: VerbatimKind.CData,
                    });

    // A plain group of references that stands in the project itself, sorted: the blanks stay
    // where they are, and the entries change places among them.
    private IReadOnlyList<ProjectNode> InOrder(
        int depth,
        ElementNode element,
        ElementKind kind)
    {
        if (!_sortReferences
            || depth != 1
            || kind != ElementKind.ItemGroup)
        {
            return element.Children;
        }

        HashSet<ElementNode> firstOfAPart
            = new(ReferenceEqualityComparer.Instance);

        foreach (var place in Places(
            isInAnElement: true,
            static _ => ElementKind.Item,
            element.Children))
        {
            if (place.BlankAbove && place.Node is ElementNode entry)
            {
                firstOfAPart.Add(entry);
            }
        }

        if (ReferenceOrder.Sorted(
            element,
            firstOfAPart.Contains,
            _text) is not { } sorted)
        {
            return element.Children;
        }

        var next
            = 0;

        return element
            .Children
            .Select(
                child => child is ElementNode
                    ? sorted[next++]
                    : child)
            .ToList();
    }

    // The nodes in their order, with the line breaks in front of each.
    private List<Place> Places(
        bool isInAnElement,
        Func<ElementNode, ElementKind> kindOf,
        IReadOnlyList<ProjectNode> nodes)
    {
        List<Place> places
            = [];

        var breaks
            = 0;

        foreach (var node in nodes)
        {
            if (node is TextNode)
            {
                breaks
                    = _text
                        .AsSpan(node.Start..node.End)
                        .Count('\n');

                continue;
            }

            var isBehind
                = breaks == 0
                && node is VerbatimNode
                {
                    Kind: VerbatimKind.Comment,
                }
                && (isInAnElement
                    || places.Count > 0);

            places.Add(
                new Place(
                    node,
                    isBehind,
                    !isBehind
                        && breaks > 1
                        && places.Count > 0));

            breaks
                = 0;
        }

        // A group's own comments stand between it and the blank line.
        var lastIsGroup
            = false;

        int? firstBelow
            = null;

        for (var index = 0;
             index < places.Count;
             index++)
        {
            if (places[index].StaysOnTheLine)
            {
                continue;
            }

            firstBelow
                ??= index;

            if (places[index].Node is not ElementNode element)
            {
                continue;
            }

            var isGroup
                = ProjectSchema.IsGroup(
                    kindOf(element));

            if (isGroup && lastIsGroup)
            {
                places[firstBelow.Value]
                    = places[firstBelow.Value] with
                    {
                        BlankAbove = true,
                    };
            }

            lastIsGroup
                = isGroup;

            firstBelow
                = null;
        }

        return places;
    }

    private readonly record struct Place(
        ProjectNode Node,
        bool StaysOnTheLine,
        bool BlankAbove);
}
