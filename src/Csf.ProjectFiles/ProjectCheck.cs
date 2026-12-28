using System.Text;
using System.Xml;
using Csf.Domain;

namespace Csf.ProjectFiles;

/// <summary>
/// The safety check of a formatted project file: what csf is about to write, read back with
/// .NET's own XML reader as MSBuild reads it, must be the project it was. Every element,
/// attribute, value, comment and instruction is there, in its order; only the white space
/// between tags may differ, where it means nothing, and the order in a group of references
/// that <see cref="ReferenceOrder"/> may sort.
/// </summary>
/// <remarks>
/// It works on the bytes, so a wrong encoding, a missing byte-order mark, a changed line
/// ending and a missing last newline fail too. It does not use the reader the layout uses.
/// </remarks>
public static class ProjectCheck
{
    private static ReadOnlySpan<byte> Mark
        =>
        [
            0xEF,
            0xBB,
            0xBF,
        ];

    /// <summary>
    /// Why <paramref name="output"/>, the bytes of the formatted file, is not safe to write in
    /// place of <paramref name="original"/>, the text read; null when it is.
    /// <paramref name="lineEnding"/> is the one for a file that has no line break yet.
    /// </summary>
    public static string? Failure(
        string original,
        ReadOnlyMemory<byte> output,
        LineEnding lineEnding,
        bool sortReferences)
        => FileFailure(
            LineEndings.Effective(
                lineEnding,
                LineEndings.Detect(original)),
            output.Span)
        ?? ContentFailure(
            original,
            output,
            sortReferences);

    private static string? FileFailure(
        LineEnding lineEnding,
        ReadOnlySpan<byte> output)
    {
        if (!output.StartsWith(Mark))
        {
            return "the output has no UTF-8 byte-order mark";
        }

        string text;

        try
        {
            text
                = new UTF8Encoding(
                    encoderShouldEmitUTF8Identifier: false,
                    throwOnInvalidBytes: true)
                    .GetString(output[Mark.Length..]);
        }
        catch (DecoderFallbackException)
        {
            return "the output is not UTF-8";
        }

        var newline
            = lineEnding == LineEnding.Crlf
            ? "\r\n"
            : "\n";

        if (LineEndings.Detect(text)
            != (lineEnding == LineEnding.Crlf
                ? LineEndingStyle.Crlf
                : LineEndingStyle.Lf))
        {
            return "the output has other line endings than the file";
        }

        return text.EndsWith(
            $">{newline}",
            StringComparison.Ordinal)
            ? null
            : "the output does not end with one newline";
    }

    private static string? ContentFailure(
        string original,
        ReadOnlyMemory<byte> output,
        bool sortReferences)
    {
        Item before;

        Item after;

        using (StringReader reader
            = new(original))
        using (var xml
            = XmlReader.Create(
                reader,
                Settings()))
        {
            before
                = Read(xml);
        }

        try
        {
            using MemoryStream stream
                = new(output.ToArray());

            using var xml
                = XmlReader.Create(
                    stream,
                    Settings());

            after
                = Read(xml);
        }
        catch (XmlException exception)
        {
            return $"the output is not well-formed: {exception.Message}";
        }

        return Difference(
            after,
            before,
            isInProject: false,
            sortReferences);
    }

    // The document as an item of its own, around what stands outside every element.
    private static Item Read(
        XmlReader xml)
    {
        Item document
            = new(
                XmlNodeType.Document,
                "",
                "",
                1,
                null);

        Stack<Item> open
            = new(
                [
                    document,
                ]);

        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.EndElement)
            {
                WithoutBlanks(open.Pop());

                continue;
            }

            var parent
                = open.Peek();

            var line
                = (xml as IXmlLineInfo)?.LineNumber
                ?? 0;

            if (xml.NodeType != XmlNodeType.Element)
            {
                parent
                    .Children
                    .Add(
                        new Item(
                            xml.NodeType,
                            xml.Name,
                            xml.Value,
                            line,
                            null));

                continue;
            }

            var kind
                = parent.Kind is { } parentKind
                ? ProjectSchema.KindOf(
                    xml.Name,
                    parentKind)
                : parent == document
                    ? ProjectSchema.KindOfRoot(xml.Name)
                    : null;

            Item element
                = new(
                    XmlNodeType.Element,
                    xml.Name,
                    xml.IsEmptyElement
                        ? "/"
                        : "",
                    line,
                    kind ?? ElementKind.Value);

            var isEmpty
                = xml.IsEmptyElement;

            while (xml.MoveToNextAttribute())
            {
                element
                    .Attributes
                    .Add(
                        (xml.Name,
                         xml.Value));
            }

            parent
                .Children
                .Add(element);

            if (!isEmpty)
            {
                open.Push(element);
            }
        }

        document
            .Children
            .RemoveAll(
                static child => child.Type is XmlNodeType.Whitespace
                    or XmlNodeType.SignificantWhitespace);

        return document;
    }

    // The blanks between tags, where the element is one whose text means nothing and holds none.
    private static void WithoutBlanks(
        Item element)
    {
        if (element.Kind != ElementKind.Value
            && !element
                .Children
                .Any(
                    static child => child.Type is XmlNodeType.Text
                        or XmlNodeType.CDATA))
        {
            element
                .Children
                .RemoveAll(
                    static child => child.Type == XmlNodeType.Whitespace);
        }
    }

    private static string? Difference(
        Item after,
        Item before,
        bool isInProject,
        bool sortReferences)
    {
        if (after.Type != before.Type
            || after.Name != before.Name)
        {
            return $"line {before.Line}: {Shown(before)} became {Shown(after)}";
        }

        if (after.Value != before.Value)
        {
            return $"line {before.Line}: the text of {Shown(before)} changed";
        }

        if (!after
            .Attributes
            .SequenceEqual(before.Attributes))
        {
            return $"line {before.Line}: the attributes of {Shown(before)} changed";
        }

        if (after
            .Children
            .Count
            != before
                .Children
                .Count)
        {
            return $"line {before.Line}: {Shown(before)} held {before.Children.Count} parts and holds {after.Children.Count}";
        }

        var mayBeSorted
            = sortReferences
            && isInProject
            && IsPlainGroup(before);

        foreach (var (childAfter, childBefore) in InOneOrder(
            after,
            mayBeSorted)
            .Zip(
                InOneOrder(
                    before,
                    mayBeSorted)))
        {
            if (Difference(
                childAfter,
                childBefore,
                before.Kind == ElementKind.Project,
                sortReferences) is { } difference)
            {
                return difference;
            }
        }

        return null;
    }

    private static string Shown(
        Item item)
        => item.Type switch
        {
            XmlNodeType.Element => $"<{item.Name}>",
            XmlNodeType.Comment => "a comment",
            XmlNodeType.Document => "the file",
            XmlNodeType.ProcessingInstruction
                or XmlNodeType.XmlDeclaration => $"<?{item.Name}?>",
            _ => "a text",
        };

    // As ReferenceOrder decides it, over the values MSBuild gets.
    private static bool IsPlainGroup(
        Item group)
        => group.Name == "ItemGroup"
        && group
            .Children
            .Count
            > 1
        && ReferenceOrder.IsSorted(
            group
                .Children[0]
                .Name)
        && IsQuiet(group)
        && group
            .Children
            .All(
                child => child.Name
                    == group
                        .Children[0]
                        .Name
                    && child.Attribute("Include") is { } include
                    && ReferenceOrder.IsPlainName(include))
        && group
            .Children
            .Select(
                static child => child.Attribute("Include")!)
            .Distinct(ReferenceOrder.NameEquality.Instance)
            .Count()
            == group
                .Children
                .Count;

    private static bool IsQuiet(
        Item item)
        => item.Type switch
        {
            XmlNodeType.Element => item
                .Attributes
                .All(
                    static attribute => !ReferenceOrder.MakesTheOrderCount(
                        attribute.Name)
                        && !ReferenceOrder.ReadsItems(attribute.Value))
                && item
                    .Children
                    .All(IsQuiet),
            XmlNodeType.Text
                or XmlNodeType.Whitespace
                or XmlNodeType.SignificantWhitespace => !ReferenceOrder
                    .ReadsItems(item.Value),
            _ => false,
        };

    private static IEnumerable<Item> InOneOrder(
        Item group,
        bool mayBeSorted)
        => mayBeSorted
        ? group
            .Children
            .OrderBy(
                static child => child.Attribute("Include")
                    ?? "",
                ReferenceOrder.Names)
        : group.Children;

    /// <summary>How a project file is read: no document type, nothing left out.</summary>
    internal static XmlReaderSettings Settings()
        => new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            IgnoreWhitespace = false,
            XmlResolver = null,
        };

    // What the reader gave. An element's value is `/` when it closes itself.
    private sealed record Item(
        XmlNodeType Type,
        string Name,
        string Value,
        int Line,
        ElementKind? Kind)
    {
        public List<(string Name, string Value)> Attributes { get; }
            = [];

        public List<Item> Children { get; }
            = [];

        public string? Attribute(
            string name)
            => Attributes
                .Where(
                    attribute => attribute.Name == name)
                .Select(static attribute => attribute.Value)
                .FirstOrDefault();
    }
}
