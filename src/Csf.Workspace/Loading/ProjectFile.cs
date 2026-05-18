using System.Collections.Concurrent;
using System.Xml.Linq;

namespace Csf.Workspace.Loading;

/// <summary>
/// A parsed SDK-style <c>.csproj</c>: its target framework(s), <c>DefineConstants</c>,
/// project references, and the <c>.cs</c> files it compiles. This is a deliberately
/// shallow parse — no MSBuild evaluation, no imported props, no conditions. It reads
/// element values directly via <see cref="XDocument"/>.
/// </summary>
public sealed record ProjectFile(
    IReadOnlyList<string> CompileFiles,
    IReadOnlyList<string> DefineConstants,
    string ProjectFilePath,
    IReadOnlyList<string> ProjectReferencePaths,
    IReadOnlyList<TargetFramework> TargetFrameworks)
{
    // Lives for the whole process lifetime and is never invalidated — correct for a single
    // CLI run where project files do not change mid-run, but unsuitable for a future
    // long-lived daemon/watch mode (which would need per-file invalidation).
    private static readonly ConcurrentDictionary<string, ProjectFile> ParseCache = new(
        StringComparer.Ordinal);

    public static ProjectFile Parse(
        string projectPath)
    {
        var fullProjectPath = Path.GetFullPath(
            projectPath);

        return ParseCache
            .GetOrAdd(
                fullProjectPath,
                static path => ParseUncached(path));
    }

    private static ProjectFile ParseUncached(
        string fullProjectPath)
    {
        var projectDirectory = Path.GetDirectoryName(
            fullProjectPath)!;

        var xDocument = XDocument.Load(
            fullProjectPath);

        return new ProjectFile(
            CompileFiles: CompileItems(
                projectDirectory,
                xDocument),
            DefineConstants: DefineConstantValues(
                xDocument),
            ProjectFilePath: fullProjectPath,
            ProjectReferencePaths: ProjectReferences(
                projectDirectory,
                xDocument),
            TargetFrameworks: TargetFrameworkValues(
                xDocument));
    }

    private static List<string> DefineConstantValues(
        XDocument xDocument)
    {
        // Order follows XML declaration order; preprocessor symbols are not sorted.
        return ElementsNamed(
            "DefineConstants",
            xDocument)
            .SelectMany(element => SplitList(element.Value))
            .Where(constant => !constant.StartsWith('$'))
            .Distinct()
            .ToList();
    }

    private static IEnumerable<XElement> ElementsNamed(
        string localName,
        XDocument xDocument)
    {
        return xDocument
            .Descendants()
            .Where(element => element.Name.LocalName == localName);
    }

    private static List<TargetFramework> TargetFrameworkValues(
        XDocument xDocument)
    {
        return ElementsNamed(
            "TargetFramework",
            xDocument)
            .Concat(
                ElementsNamed(
                "TargetFrameworks",
                xDocument))
            .SelectMany(element => SplitList(element.Value))
            .Select(moniker => new TargetFramework(moniker))
            .Distinct()
            .ToList();
    }

    private static void ApplyCompileElement(
        XElement compileElement,
        HashSet<string> compileFiles,
        string projectDirectory)
    {
        var include = compileElement
            .Attribute(
                "Include")?.Value;

        if (!string.IsNullOrEmpty(
            include))
        {
            compileFiles
                .Add(
                    ResolveRelative(
                    projectDirectory,
                    include));
        }

        var remove = compileElement
            .Attribute(
                "Remove")?.Value;

        if (!string.IsNullOrEmpty(
            remove))
        {
            compileFiles
                .Remove(
                    ResolveRelative(
                    projectDirectory,
                    remove));
        }
    }

    private static string ResolveRelative(
        string projectDirectory,
        string relativePath)
    {
        return Path.GetFullPath(
            Path.Combine(
                projectDirectory,
                relativePath
                    .Replace(
                        '\\',
                        Path.DirectorySeparatorChar)));
    }

    private static List<string> CompileItems(
        string projectDirectory,
        XDocument xDocument)
    {
        var compileFiles
            = DefaultCompileItemsEnabled(
                xDocument)
                ? DefaultCompileGlob(
                    projectDirectory)
                : [];

        foreach (var compileElement in ElementsNamed("Compile", xDocument))
        {
            ApplyCompileElement(
                compileElement,
                compileFiles,
                projectDirectory);
        }

        return compileFiles
            .OrderBy(
                file => file,
                StringComparer.Ordinal)
            .ToList();
    }

    private static bool DefaultCompileItemsEnabled(
        XDocument xDocument)
    {
        return !ElementsNamed(
            "EnableDefaultCompileItems",
            xDocument)
            .Any(
                element =>
                element
                    .Value
                    .Equals(
                        "false",
                        StringComparison.OrdinalIgnoreCase));
    }

    private static HashSet<string> DefaultCompileGlob(
        string projectDirectory)
    {
        return Directory
            .EnumerateFiles(
                projectDirectory,
                "*.cs",
                SearchOption.AllDirectories)
            .Where(file => !IsInBuildDirectory(file, projectDirectory))
            .Select(
                Path.GetFullPath)
            .ToHashSet(
                StringComparer.Ordinal);
    }

    private static bool IsInBuildDirectory(
        string path,
        string projectDirectory)
    {
        var separator = Path.DirectorySeparatorChar;

        var relativePath = Path.GetRelativePath(
            projectDirectory,
            path);

        return relativePath.StartsWith($"obj{separator}", StringComparison.Ordinal) || relativePath.StartsWith($"bin{separator}", StringComparison.Ordinal);
    }

    private static List<string> ProjectReferences(
        string projectDirectory,
        XDocument xDocument)
    {
        return ElementsNamed(
            "ProjectReference",
            xDocument)
            .Select(element => element.Attribute("Include")?.Value)
            .Where(include => !string.IsNullOrEmpty(include))
            .Select(include => ResolveRelative(projectDirectory, include!))
            .Distinct()
            .ToList();
    }

    private static string[] SplitList(
        string value)
    {
        return value
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
