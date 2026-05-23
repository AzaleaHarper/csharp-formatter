namespace Csf.Workspace.Loading;

/// <summary>The project universe for a format run, and the solution it came from (if any).</summary>
public sealed record SolutionScope(
    IReadOnlyList<string> ProjectPaths,
    string? SolutionPath);

/// <summary>
/// Resolves the file universe the reorder must see. The universe is the enclosing
/// solution: walk up from the formatted files to the nearest <c>.sln</c> and take every
/// project it lists. With no <c>.sln</c>, fall back to the reachable project graph — the
/// <c>.csproj</c> owning each formatted file plus the transitive closure of its
/// <c>ProjectReference</c>s.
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
                SolutionFile.ProjectPaths(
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
            .Select(file => Path.GetDirectoryName(Path.GetFullPath(file)))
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

    private static List<string> ReachableProjectGraph(
        IReadOnlyList<string> formattedFiles)
    {
        var graph
            = new HashSet<string>(
                StringComparer.Ordinal);

        var pending
            = new Queue<string>();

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
                Path.GetDirectoryName(
                    Path.GetFullPath(
                        file)));

        if (owningProject is null)
        {
            return;
        }

        pending
            .Enqueue(
                owningProject);
    }

    private static void DrainProjectGraph(
        HashSet<string> graph,
        Queue<string> pending)
    {
        while (pending.Count > 0)
        {
            var projectPath
                = pending
                    .Dequeue();

            if (!File.Exists(projectPath)
                || !graph.Add(projectPath))
            {
                continue;
            }

            foreach (string reference in ProjectFile.Parse(projectPath).ProjectReferencePaths)
            {
                pending
                    .Enqueue(
                        reference);
            }
        }
    }

    private static int DirectoryDepth(
        string path)
        => Path.GetDirectoryName(
            path)!
            .Count(character => character == Path.DirectorySeparatorChar);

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

    private static string? FirstSlnIn(
        string directory)
        => Directory
            .EnumerateFiles(
                directory,
                "*.sln")
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .FirstOrDefault();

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

    private static string? SolutionInAncestor(
        string startDirectory)
        => DirectoryWalk
            .Ancestors(
                startDirectory)
            .Select(
                FirstSlnIn)
            .OfType<string>()
            .FirstOrDefault();
}
