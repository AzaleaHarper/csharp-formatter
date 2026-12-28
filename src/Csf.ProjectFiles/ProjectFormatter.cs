using System.Xml;

namespace Csf.ProjectFiles;

/// <summary>
/// A formatted project file. <see cref="Text"/> is null when csf left the file as it is, and
/// <see cref="Message"/> says why: with <see cref="IsError"/> because it is not well-formed.
/// </summary>
public sealed record FormattedProject(
    string? Text,
    bool IsError = false,
    int? Line = null,
    int? Column = null,
    string? Message = null);

/// <summary>
/// Formats the text of a project file: an MSBuild project, a file of properties or targets, or
/// a <c>.slnx</c> solution (spec § 16).
/// </summary>
public static class ProjectFormatter
{
    // No project nests like this, and each level takes some of the stack.
    private const int MaxDepth
        = 200;

    private const string SkipMarker
        = "@csformat-skip";

    /// <summary>The id of the one rewrite, <c>csf_rule_sort_references</c> in <c>.editorconfig</c>.</summary>
    public const string SortReferencesRuleId
        = ReferenceOrder.RuleId;

    /// <summary>The extensions of the files csf formats as project files.</summary>
    public static IReadOnlyList<string> Extensions { get; }
        =
        [
            ".csproj",
            ".proj",
            ".props",
            ".slnx",
            ".sqlproj",
            ".targets",
            ".vbproj",
        ];

    /// <summary>Formats a text whose lines end in <c>\n</c>.</summary>
    public static FormattedProject Format(
        bool sortReferences,
        string text)
    {
        if (text
            .AsSpan()
            .TrimStart(" \t\r\n") is not [
            '<',
            ..,
        ])
        {
            return LeftAlone("the file is not XML");
        }

        if (HasDocumentType(text))
        {
            return LeftAlone("the file has a document type declaration");
        }

        string? rootName
            = null;

        try
        {
            using StringReader reader
                = new(text);

            using var xml
                = XmlReader.Create(
                    reader,
                    ProjectCheck.Settings());

            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.XmlDeclaration
                    && xml.GetAttribute("encoding") is { } encoding
                    && !encoding.Equals(
                        "utf-8",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return LeftAlone(
                        $"the file says it is in {encoding}, and csf writes UTF-8");
                }

                if (xml.NodeType == XmlNodeType.Element)
                {
                    rootName
                        ??= xml.Name;
                }

                if (xml.Depth > MaxDepth)
                {
                    return LeftAlone(
                        $"the file nests more than {MaxDepth} levels deep");
                }
            }
        }
        catch (XmlException exception)
        {
            return new FormattedProject(
                null,
                IsError: true,
                exception.LineNumber,
                exception.LinePosition,
                exception.Message);
        }

        return ProjectSchema.KindOfRoot(rootName!) is { } rootKind
            ? new FormattedProject(
                ProjectLayout.Of(
                    ProjectReader.Read(text),
                    rootKind,
                    sortReferences,
                    text))
            : LeftAlone(
                $"its root element is <{rootName}>, not <Project> or <Solution>");
    }

    private static FormattedProject LeftAlone(
        string message)
        => new(
            null,
            Message: message);

    private static bool HasDocumentType(
        string text)
        => text
            .AsSpan(
                Header(text).End)
            .StartsWith("<!");

    /// <summary>
    /// The comments in front of the root element: where <c>&lt;!-- @csformat-skip --&gt;</c>
    /// switches csf off for the file, and where a tool says it wrote it.
    /// </summary>
    public static IEnumerable<string> HeaderComments(
        string text)
        => Header(text).Comments;

    // What stands in front of the root element or the document type: blanks, comments and
    // instructions, up to the first thing that is none, or that is not closed.
    private static (List<string> Comments, int End) Header(
        string text)
    {
        List<string> comments
            = [];

        var position
            = 0;

        while (true)
        {
            while (position < text.Length
                && XmlText.IsBlank(text[position]))
            {
                position++;
            }

            var isComment
                = text
                    .AsSpan(position)
                    .StartsWith("<!--");

            if (!isComment
                && !text
                    .AsSpan(position)
                    .StartsWith("<?"))
            {
                return (comments,
                        position);
            }

            var end
                = text.IndexOf(
                    isComment
                        ? "-->"
                        : "?>",
                    position,
                    StringComparison.Ordinal);

            if (end < 0)
            {
                return (comments,
                        text.Length);
            }

            if (isComment
                && end
                    >= position
                        + "<!--".Length)
            {
                comments.Add(
                    text[
                        (position
                            + "<!--".Length)..end]);
            }

            position
                = end
                + (isComment
                    ? "-->".Length
                    : "?>".Length);
        }
    }

    /// <summary>Whether csf formats the file as a project file, by its extension.</summary>
    public static bool IsProjectFile(
        string path)
        => Extensions.Any(
            extension => path.EndsWith(
                extension,
                StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a comment in front of the root element switches csf off for the file.</summary>
    public static bool IsSkipped(
        string text)
        => text.Contains(
            SkipMarker,
            StringComparison.Ordinal)
        && HeaderComments(text)
            .Any(
                static comment => IsMarker(
                    comment
                        .AsSpan()
                        .Trim()));

    // A note may follow it; `@csformat-skip-something` is another marker.
    private static bool IsMarker(
        ReadOnlySpan<char> comment)
        => comment.StartsWith(SkipMarker)
        && (comment.Length == SkipMarker.Length
            || !(char.IsLetterOrDigit(comment[SkipMarker.Length])
                || comment[SkipMarker.Length] is '-' or '_'));
}
