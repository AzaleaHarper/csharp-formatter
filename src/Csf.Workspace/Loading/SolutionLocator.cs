namespace Csf.Workspace.Loading;

/// <summary>The project universe for a format run, and the solution it came from (if any).</summary>
public sealed record SolutionScope(
    IReadOnlyList<string> ProjectPaths,
    string? SolutionPath);

/// <summary>
/// Resolves the file universe the reorder must see. The universe is the enclosing
/// solution: walk up from the formatted files to the nearest solution (<c>.slnx</c> preferred,
/// else <c>.sln</c>) and take every project it lists. With no solution, fall back to the
/// reachable project graph — the <c>.csproj</c> owning each formatted file plus the transitive
/// closure of its <c>ProjectReference</c>s.
/// </summary>
public static class SolutionLocator
{
    public static SolutionScope Locate(
        IReadOnlyList<string> formattedFiles)
    {
        var solutionPath
            = NearestSolution(
                formattedFiles);

        if (solutionPath is not null)
        {
            return new SolutionScope(
                SolutionFile
                    .ProjectPaths(
                        solutionPath),
                solutionPath);
        }

        return new SolutionScope(
            ReachableProjectGraph(
                formattedFiles),
            SolutionPath: null);
    }

    private static string? NearestSolution(
        IReadOnlyList<string> formattedFiles)
        => formattedFiles
            .Select(
                file =>
                    Path
                        .GetDirectoryName(
                            Path
                                .GetFullPath(
                                    file)))
            .OfType<string>()
            .Select(
                SolutionInAncestor)
            .OfType<string>()
            .Distinct()
        // Prefer the OUTERMOST solution. A subtree can carry its own narrow
        // .sln (e.g. a test project's solution) below the repo-root one; each
        // file's "nearest" ancestor would otherwise let that sub-solution win
        // and drop the projects owning files elsewhere in the scope. The
        // shallowest directory is the enclosing solution that lists them all.
            .OrderBy(
                DirectoryDepth)
            .FirstOrDefault();

    private static string? SolutionInAncestor(
        string startDirectory)
        => DirectoryWalk
            .Ancestors(
                startDirectory)
            .Select(
                FirstSolutionIn)
            .OfType<string>()
            .FirstOrDefault();

    // The nearest solution in a directory, preferring `.slnx` (the modern XML format) over a
    // co-located `.sln` — a repo mid-migration may carry both, and the `.slnx` is the source of
    // truth there. Matched on exact extension (Path.GetExtension), not a `*.sln` glob, because the
    // glob would also match `.slnx` on some platforms.
    private static string? FirstSolutionIn(
        string directory)
        => FirstSolutionWithExtension(
            directory,
            ".slnx")
            ?? FirstSolutionWithExtension(
                directory,
                ".sln");

    private static string? FirstSolutionWithExtension(
        string directory,
        string extension)
        => Directory
            .EnumerateFiles(
                directory)
            .Where(
                path =>
                    Path
                        .GetExtension(
                            path)
                        .Equals(
                            extension,
                            StringComparison.OrdinalIgnoreCase))
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .FirstOrDefault();

    private static int DirectoryDepth(
        string path)
        => Path
            .GetDirectoryName(
                path)!
            .Count(character => character == Path.DirectorySeparatorChar);

    private static List<string> ReachableProjectGraph(
        IReadOnlyList<string> formattedFiles)
    {
        HashSet<string> graph
            = new(
                StringComparer.Ordinal);

        Queue<string> pending
            = new();

        foreach (string file in formattedFiles)
        {
            EnqueueOwningProject(
                file,
                pending);
        }

        DrainProjectGraph(
            graph,
            pending);

        return graph
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .ToList();
    }

    private static void EnqueueOwningProject(
        string file,
        Queue<string> pending)
    {
        var owningProject
            = OwningProject(
                Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                file)));

        if (owningProject is null)
        {
            return;
        }

        pending
            .Enqueue(
                owningProject);
    }

    private static string? OwningProject(
        string? startDirectory)
    {
        if (startDirectory is null)
        {
            return null;
        }

        return DirectoryWalk
            .Ancestors(
                startDirectory)
            .Select(
                FirstCsprojIn)
            .OfType<string>()
            .FirstOrDefault();
    }

    private static string? FirstCsprojIn(
        string directory)
        => Directory
            .EnumerateFiles(
                directory,
                "*.csproj")
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .FirstOrDefault();

    private static void DrainProjectGraph(
        HashSet<string> graph,
        Queue<string> pending)
    {
        // Tracks every path dequeued (whether or not it parsed) to prevent re-queuing
        // the same path and cycling, independently of whether the project joins `graph`.
        HashSet<string> visited
            = new(
                StringComparer.Ordinal);

        while (pending.Count > 0)
        {
            var projectPath
                = pending
                    .Dequeue();

            if (!File
                    .Exists(
                        projectPath)
                || !visited
                    .Add(
                        projectPath))
            {
                continue;
            }

            // A malformed .csproj must not collapse the whole run — the project simply
            // isn't loaded, so its files get the BCL fallback, consistent with graceful
            // degradation. Do not enqueue its references either.
            ProjectFile projectFile;

            try
            {
                projectFile
                    = ProjectFile
                        .Parse(
                            projectPath);
            }
            catch (Exception exception)
            when (exception is IOException
                or System.Xml.XmlException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                continue;
            }

            graph
                .Add(
                    projectPath);

            foreach (string reference in projectFile
                    .ProjectReferencePaths)
            {
                pending
                    .Enqueue(
                        reference);
            }
        }
    }
}
