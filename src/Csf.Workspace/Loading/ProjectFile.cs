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
    string Path,
    IReadOnlyList<string> ProjectReferencePaths,
    IReadOnlyList<TargetFramework> TargetFrameworks)
{
    public static ProjectFile Parse(
        string projectPath)
    {
        var fullProjectPath
            = System
                .IO
                .Path
                .GetFullPath(
                    projectPath);

        var projectDirectory = System
            .IO
            .Path
            .GetDirectoryName(
                fullProjectPath)!;

        var xDocument = XDocument.Load(
            fullProjectPath);

        return new ProjectFile(
            CompileFiles: CompileItems(
                projectDirectory,
                xDocument),
            DefineConstants: DefineConstantValues(
                xDocument),
            Path: fullProjectPath,
            ProjectReferencePaths: ProjectReferences(
                projectDirectory,
                xDocument),
            TargetFrameworks: TargetFrameworkValues(
                xDocument));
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

    private static IEnumerable<XElement> ElementsNamed(
        string localName,
        XDocument xDocument)
    {
        return xDocument
            .Descendants()
            .Where(element => element.Name.LocalName == localName);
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
                System
                .IO
                .Path
                .GetFullPath)
            .ToHashSet(
                StringComparer.Ordinal);
    }

    private static List<string> DefineConstantValues(
        XDocument xDocument)
    {
        return ElementsNamed(
            "DefineConstants",
            xDocument)
            .SelectMany(element => SplitList(element.Value))
            .Where(constant => !constant.StartsWith('$'))
            .Distinct()
            .ToList();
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
        return System
            .IO
            .Path
            .GetFullPath(
                System
                .IO
                .Path
                .Combine(
                    projectDirectory,
                    relativePath
                    .Replace(
                        '\\',
                        System
                        .IO
                        .Path
                        .DirectorySeparatorChar)));
    }

    private static bool IsInBuildDirectory(
        string path,
        string projectDirectory)
    {
        var separator
            = System
                .IO
                .Path
                .DirectorySeparatorChar;

        var relativePath
            = System
                .IO
                .Path
                .GetRelativePath(
                    projectDirectory,
                    path);

        return relativePath.StartsWith($"obj{separator}", StringComparison.Ordinal) || relativePath.StartsWith($"bin{separator}", StringComparison.Ordinal);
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
