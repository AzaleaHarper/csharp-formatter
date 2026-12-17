using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Csf.Workspace.Loading;

/// <summary>
/// Reads the absolute paths of the <c>.csproj</c> files a solution lists, from the
/// solution text alone, in the classic <c>.sln</c> or the XML <c>.slnx</c> format.
/// Solution folders and non-C# projects are skipped.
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

    // Elements are matched by local name, so a future schema namespace does not silently
    // drop every project.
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

    // Project("{type-guid}") = "Name", "relative\path", "{guid}"; group 1 is the path.
    [GeneratedRegex(
        """^Project\("\{[^}]*\}"\)\s*=\s*"[^"]*",\s*"([^"]+)",""",
        RegexOptions.Multiline)]
    private static partial Regex ProjectLineRegex();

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
