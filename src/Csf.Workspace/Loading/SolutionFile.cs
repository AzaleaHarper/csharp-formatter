using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Csf.Workspace.Loading;

/// <summary>
/// Parses a Visual Studio solution into the absolute paths of the <c>.csproj</c> files it
/// lists. Both formats are supported: the classic flat-line <c>.sln</c> and the XML
/// <c>.slnx</c> (the modern format, e.g. a repo migrated via <c>dotnet sln migrate</c>).
/// Solution folders and non-C# projects are skipped. No MSBuild evaluation is needed —
/// the project list is read directly from the solution text.
/// </summary>
public static partial class SolutionFile
{
    public static IReadOnlyList<string> ProjectPaths(
        string solutionPath)
    {
        var directory
            = Path
                .GetDirectoryName(
                    Path
                        .GetFullPath(
                            solutionPath))!;

        return IsSlnx(
            solutionPath)
            ? SlnxProjectPaths(
                directory,
                solutionPath)
            : SlnProjectPaths(
                directory,
                solutionPath);
    }

    private static bool IsSlnx(
        string solutionPath)
        => Path
            .GetExtension(
                solutionPath)
            .Equals(
                ".slnx",
                StringComparison.OrdinalIgnoreCase);

    // The XML `.slnx`: `<Solution>` with `<Project Path="…"/>` elements (optionally nested in
    // `<Folder>`). Read namespace-agnostically by local name, so a future schema namespace does
    // not silently drop every project. Paths are `/`-separated; AddIfCsproj normalizes the
    // separator and resolves them against the solution directory, exactly as for `.sln`.
    private static List<string> SlnxProjectPaths(
        string directory,
        string solutionPath)
    {
        var document
            = XDocument
                .Load(
                    solutionPath);

        List<string> projectPaths
            = new();

        foreach (var projectElement in document
                .Descendants()
                .Where(
                    element =>
                        element.Name.LocalName == "Project"))
        {
            if (projectElement
                    .Attribute(
                        "Path")
                    ?.Value is not { } relativePath)
            {
                continue;
            }

            AddIfCsproj(
                projectPaths,
                relativePath,
                directory);
        }

        return projectPaths;
    }

    // The classic `.sln`: a flat line list, one `Project(...)` line per project.
    private static List<string> SlnProjectPaths(
        string directory,
        string solutionPath)
    {
        var content
            = File
                .ReadAllText(
                    solutionPath);

        List<string> projectPaths
            = new();

        foreach (Match match in ProjectLineRegex()
                .Matches(
                    content))
        {
            AddIfCsproj(
                projectPaths,
                match.Groups[1].Value,
                directory);
        }

        return projectPaths;
    }

    // A `.sln` project line: Project("{type-guid}") = "Name", "relative\path", "{guid}".
    // Group 1 captures the relative project path (the second quoted field).
    [GeneratedRegex(
        """^Project\("\{[^}]*\}"\)\s*=\s*"[^"]*",\s*"([^"]+)",""",
        RegexOptions.Multiline)]
    private static partial Regex ProjectLineRegex();

    // Parameters alphabetized: projectPaths, relativePath, solutionDirectory.
    private static void AddIfCsproj(
        List<string> projectPaths,
        string relativePath,
        string solutionDirectory)
    {
        if (!relativePath
            .EndsWith(
                ".csproj",
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var nativeRelativePath
            = relativePath
                .Replace(
                    '\\',
                    Path.DirectorySeparatorChar);

        projectPaths
            .Add(
                Path
                    .GetFullPath(
                        Path
                            .Combine(
                                solutionDirectory,
                                nativeRelativePath)));
    }
}
