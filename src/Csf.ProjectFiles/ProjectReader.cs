namespace Csf.ProjectFiles;

/// <summary>
/// Cuts the text of a project file into its tags and what stands between them, each piece as
/// it is written. The text is known to be well-formed XML without a document type: .NET's own
/// reader has read it first (<see cref="ProjectFormatter"/>), so nothing is checked here.
/// </summary>
internal sealed class ProjectReader
{
    private int _position;

    private readonly string _text;

    private ProjectReader(
        string text)
        => _text = text;

    /// <summary>The pieces outside every element, the root element among them.</summary>
    public static IReadOnlyList<ProjectNode> Read(
        string text)
        => new ProjectReader(text)
            .ReadNodes();

    // Up to the end tag of the element they are in, or the end of the text.
    private List<ProjectNode> ReadNodes()
    {
        List<ProjectNode> nodes
            = [];

        while (_position < _text.Length
            && !At("</"))
        {
            nodes.Add(ReadNode());
        }

        return nodes;
    }

    private ProjectNode ReadNode()
    {
        if (At("<!--"))
        {
            return ReadVerbatim(
                "-->",
                VerbatimKind.Comment);
        }

        if (At("<![CDATA["))
        {
            return ReadVerbatim(
                "]]>",
                VerbatimKind.CData);
        }

        if (At("<?"))
        {
            // `<?xml` and white space is the declaration; `<?xml-stylesheet` is not.
            var isDeclaration
                = At("<?xml")
                && char.IsWhiteSpace(
                    _text[
                        _position
                            + "<?xml".Length]);

            return ReadVerbatim(
                "?>",
                isDeclaration
                    ? VerbatimKind.Declaration
                    : VerbatimKind.Instruction);
        }

        return At("<")
            ? ReadElement()
            : ReadText();
    }

    private bool At(
        string start)
        => _text
            .AsSpan(_position)
            .StartsWith(
                start,
                StringComparison.Ordinal);

    private VerbatimNode ReadVerbatim(
        string end,
        VerbatimKind kind)
    {
        var start
            = _position;

        _position
            = _text.IndexOf(
                end,
                start,
                StringComparison.Ordinal)
            + end.Length;

        return new VerbatimNode(
            start,
            _position,
            kind);
    }

    private ElementNode ReadElement()
    {
        var start
            = _position;

        _position++;

        var name
            = ReadName();

        List<AttributeNode> attributes
            = [];

        SkipBlanks();

        while (_text[_position] is not ('/' or '>'))
        {
            attributes.Add(ReadAttribute());

            SkipBlanks();
        }

        if (_text[_position] == '/')
        {
            _position
                += "/>".Length;

            return new ElementNode(
                start,
                _position,
                name,
                attributes,
                [],
                _position,
                _position,
                ClosesItself: true);
        }

        _position++;

        var contentStart
            = _position;

        var children
            = ReadNodes();

        var contentEnd
            = _position;

        _position
            = _text.IndexOf(
                '>',
                _position)
            + 1;

        return new ElementNode(
            start,
            _position,
            name,
            attributes,
            children,
            contentStart,
            contentEnd,
            ClosesItself: false);
    }

    private AttributeNode ReadAttribute()
    {
        var name
            = ReadName();

        SkipBlanks();

        _position++;

        SkipBlanks();

        var start
            = _position;

        _position
            = _text.IndexOf(
                _text[start],
                start + 1)
            + 1;

        return new AttributeNode(
            name,
            _text[start.._position]);
    }

    private string ReadName()
    {
        var start
            = _position;

        while (!XmlText.IsBlank(_text[_position])
            && _text[_position] is not ('='
                or '/'
                or '>'))
        {
            _position++;
        }

        return _text[start.._position];
    }

    private void SkipBlanks()
    {
        while (XmlText.IsBlank(_text[_position]))
        {
            _position++;
        }
    }

    private TextNode ReadText()
    {
        var start
            = _position;

        var next
            = _text.IndexOf(
                '<',
                start);

        _position
            = next < 0
            ? _text.Length
            : next;

        return new TextNode(
            start,
            _position,
            XmlText.IsBlank(
                _text.AsSpan(start.._position)));
    }
}
