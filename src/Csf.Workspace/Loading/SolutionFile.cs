using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>
/// Parses a Visual Studio <c>.sln</c> file into the absolute paths of the
/// <c>.csproj</c> files it lists. Solution folders and non-C# projects are skipped.
/// The <c>.sln</c> grammar is a flat line list — no MSBuild evaluation is needed.
/// </summary>
public static partial class SolutionFile
{
    public static IReadOnlyList<string> ProjectPaths(
        string solutionPath)
    {
        var directory
            = Path.GetDirectoryName(
                Path.GetFullPath(
                    solutionPath))!;

        var content
            = File.ReadAllText(
                solutionPath);

        var projectPaths
            = new List<string>();

        foreach (Match match in ProjectLineRegex().Matches(content))
        {
            AddIfCsproj(
                projectPaths,
                match
                    .Groups[1]
                    .Value,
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
                Path.GetFullPath(
                    Path.Combine(
                        solutionDirectory,
                        nativeRelativePath)));
    }
}
