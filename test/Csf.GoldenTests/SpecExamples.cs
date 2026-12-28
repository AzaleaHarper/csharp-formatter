namespace Csf.GoldenTests;

/// <summary>
/// One before/after example of <c>docs/formatting-spec.md</c>: the code of its
/// <c>before</c> block, the code of its <c>after</c> block, and the words on the before
/// fence that say how it is formatted (<c>workspace</c>: inside a project; <c>manual</c>:
/// not by the test at all; <c>key=value</c>: with that line in its <c>.editorconfig</c>).
/// </summary>
internal sealed record SpecExample(
    string After,
    string Before,
    string Extension,
    string Id,
    bool IsManual,
    bool NeedsWorkspace,
    IReadOnlyList<string> Settings);

/// <summary>
/// Reads the examples out of <c>docs/formatting-spec.md</c> and writes an example's
/// after block back. The convention: a pair of fenced blocks whose info strings are
/// <c>```csharp before id=&lt;id&gt;</c> and <c>```csharp after id=&lt;id&gt;</c>, or
/// <c>```cshtml</c> for a view, <c>```csproj</c>, <c>```props</c> and so on for a project file, the same id on both, each id once in the document; the before fence may also carry
/// <c>workspace</c>, <c>manual</c> and <c>.editorconfig</c> lines written <c>key=value</c>.
/// </summary>
internal static class SpecExamples
{
    private const string AfterKind
        = "after";

    private const string BeforeKind
        = "before";

    private const string Fence
        = "```";

    private const string IdPrefix
        = "id=";

    // The language of an example's fence, and the extension of the file it is formatted as.
    private static readonly Dictionary<string, string> Extensions
        = new(StringComparer.Ordinal)
        {
            ["csharp"] = ".cs",
            ["cshtml"] = ".cshtml",
            ["csproj"] = ".csproj",
            ["props"] = ".props",
            ["slnx"] = ".slnx",
            ["targets"] = ".targets",
        };

    /// <summary>
    /// The document as the tests read it: copied beside the test assembly by the project.
    /// </summary>
    public static string BuiltDocumentPath
        => Path.Combine(
            AppContext.BaseDirectory,
            "formatting-spec.md");

    /// <summary>
    /// The document in the repository, which regeneration writes.
    /// </summary>
    public static string RepositoryDocumentPath
        => Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                "..",
                "..",
                "docs",
                "formatting-spec.md"));

    /// <summary>
    /// Every example of <paramref name="document"/>, in document order. Throws when a block
    /// is unpaired, an id repeats, or a fence carries a word this convention does not know.
    /// </summary>
    public static IReadOnlyList<SpecExample> Parse(
        string document)
    {
        Dictionary<string, string> befores
            = new(StringComparer.Ordinal);

        Dictionary<string, string> afters
            = new(StringComparer.Ordinal);

        HashSet<string> manual
            = new(StringComparer.Ordinal);

        Dictionary<string, List<string>> settings
            = new(StringComparer.Ordinal);

        Dictionary<string, string> extensions
            = new(StringComparer.Ordinal);

        HashSet<string> workspace
            = new(StringComparer.Ordinal);

        List<string> order
            = [];

        var lines
            = Lines(document);

        for (var index = 0;
             index < lines.Count;
             index++)
        {
            if (!TryParseFence(
                out var extension,
                out var id,
                out var kind,
                lines[index],
                out var words))
            {
                continue;
            }

            var end
                = lines.FindIndex(
                    index + 1,
                    line => line == Fence);

            if (end < 0)
            {
                throw new InvalidDataException(
                    $"the {kind} block of example {id} is not closed");
            }

            var code
                = string.Join(
                    "\n",
                    lines.GetRange(
                        index + 1,
                        end
                            - index
                            - 1));

            var blocks
                = kind == BeforeKind
                ? befores
                : afters;

            if (!blocks.TryAdd(
                id,
                code))
            {
                throw new InvalidDataException(
                    $"example {id} has two {kind} blocks");
            }

            if (kind == BeforeKind)
            {
                order.Add(id);

                extensions.Add(
                    id,
                    extension);

                foreach (var word in words)
                {
                    if (word.Contains('='))
                    {
                        if (!settings.TryGetValue(
                            id,
                            out var ownSettings))
                        {
                            settings[id]
                                = ownSettings = [];
                        }

                        ownSettings.Add(word);

                        continue;
                    }

                    var known
                        = word switch
                        {
                            "manual" => manual.Add(id),
                            "workspace" => workspace.Add(id),
                            _ => false,
                        };

                    if (!known)
                    {
                        throw new InvalidDataException(
                            $"the before fence of example {id} carries the unknown word '{word}'");
                    }
                }
            }
            else if (words.Count > 0)
            {
                throw new InvalidDataException(
                    $"the after fence of example {id} carries words of its own");
            }

            index
                = end;
        }

        foreach (var id in afters.Keys)
        {
            if (!befores.ContainsKey(id))
            {
                throw new InvalidDataException(
                    $"example {id} has an after block and no before block");
            }
        }

        return order
            .Select(
                id => new SpecExample(
                    After: afters.TryGetValue(
                        id,
                        out var after)
                        ? after
                        : throw new InvalidDataException(
                            $"example {id} has a before block and no after block"),
                    Before: befores[id],
                    Extension: extensions[id],
                    Id: id,
                    IsManual: manual.Contains(id),
                    NeedsWorkspace: workspace.Contains(id),
                    Settings: settings.TryGetValue(
                        id,
                        out var ownSettings)
                        ? ownSettings
                        : []))
            .ToList();
    }

    /// <summary>
    /// <paramref name="document"/> with the after block of example <paramref name="id"/>
    /// holding <paramref name="code"/>.
    /// </summary>
    public static string WithAfter(
        string code,
        string document,
        string id)
    {
        var lines
            = Lines(document);

        var start
            = lines.FindIndex(
                line => TryParseFence(
                    out _,
                    out var fenceId,
                    out var kind,
                    line,
                    out _)
                    && kind == AfterKind
                    && fenceId == id);

        if (start < 0)
        {
            throw new InvalidDataException($"example {id} has no after block");
        }

        var end
            = lines.FindIndex(
                start + 1,
                line => line == Fence);

        lines.RemoveRange(
            start + 1,
            end
                - start
                - 1);

        lines.InsertRange(
            start + 1,
            Lines(code));

        return string.Join(
            "\n",
            lines);
    }

    // The document's lines, line endings dropped: the document is LF, and a CRLF checkout
    // reads the same.
    private static List<string> Lines(
        string text)
        => text
            .Replace(
                "\r\n",
                "\n",
                StringComparison.Ordinal)
            .Split('\n')
            .ToList();

    // An example fence: ```csharp, ```cshtml, ```csproj ... <before|after> id=<id> [word ...], a word with `=` in it a
    // line of the example's .editorconfig. Any other line, a plain ```csharp fence included,
    // is not one.
    private static bool TryParseFence(
        out string extension,
        out string id,
        out string kind,
        string line,
        out IReadOnlyList<string> words)
    {
        extension
            = "";

        kind
            = "";

        id
            = "";

        words
            = [];

        if (!line.StartsWith(
            Fence,
            StringComparison.Ordinal))
        {
            return false;
        }

        var language
            = line[Fence.Length..].Split(' ')[0];

        if (!Extensions.TryGetValue(
            language,
            out var known))
        {
            return false;
        }

        var parts
            = line[
                (Fence.Length + language.Length)..]
                .Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 2
            || parts[0] is not (BeforeKind or AfterKind)
            || !parts[1].StartsWith(
                IdPrefix,
                StringComparison.Ordinal))
        {
            return false;
        }

        extension
            = known;

        kind
            = parts[0];

        id
            = parts[1][IdPrefix.Length..];

        words
            = parts[2..];

        return true;
    }
}
