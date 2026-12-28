namespace Csf.ProjectFiles;

/// <summary>A piece of a project file: where it stands in the text, and its line.</summary>
internal abstract record ProjectNode(
    int Start,
    int End);

/// <summary>White space or text between tags, as written.</summary>
internal sealed record TextNode(
    int Start,
    int End,
    bool IsBlank)
    : ProjectNode(
        Start,
        End);

/// <summary>
/// A comment, a processing instruction, the XML declaration or a CDATA section: copied as
/// written.
/// </summary>
internal sealed record VerbatimNode(
    int Start,
    int End,
    VerbatimKind Kind)
    : ProjectNode(
        Start,
        End);

internal enum VerbatimKind
{
    CData,
    Comment,
    Declaration,
    Instruction,
}

/// <summary>An attribute: its name and its value as written, quotes included.</summary>
internal sealed record AttributeNode(
    string Name,
    string QuotedValue)
{
    public ReadOnlySpan<char> Value
        => QuotedValue.AsSpan()[1..^1];
}

/// <summary>
/// An element. What stands between its tags is the text from <paramref name="ContentStart"/>
/// to <paramref name="ContentEnd"/>, and <paramref name="Children"/> in pieces.
/// </summary>
internal sealed record ElementNode(
    int Start,
    int End,
    string Name,
    IReadOnlyList<AttributeNode> Attributes,
    IReadOnlyList<ProjectNode> Children,
    int ContentStart,
    int ContentEnd,
    bool ClosesItself)
    : ProjectNode(
        Start,
        End)
{
    public AttributeNode? Attribute(
        string name)
        => Attributes.FirstOrDefault(
            attribute => attribute.Name == name);
}
