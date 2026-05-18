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
        var solutionPath = NearestSolution(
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
            .FirstOrDefault();

    private static List<string> ReachableProjectGraph(
        IReadOnlyList<string> formattedFiles)
    {
        var graph = new HashSet<string>(
            StringComparer.Ordinal);

        var pending = new Queue<string>();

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
        var owningProject = OwningProject(
            Path.GetDirectoryName(
                Path.GetFullPath(
                    file)));

        if (!(owningProject is not null))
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

            if (!graph.Add(projectPath)
                || !File.Exists(projectPath))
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

    private static string? OwningProject(
        string? startDirectory)
    {
        var directory = startDirectory;

        while (directory is not null)
        {
            var project
                = Directory
                    .EnumerateFiles(
                        directory,
                        "*.csproj")
                    .OrderBy(
                        path => path,
                        StringComparer.Ordinal)
                    .FirstOrDefault();

            if (project is not null)
            {
                return project;
            }

            directory = Path.GetDirectoryName(
                directory);
        }

        return null;
    }

    private static string? SolutionInAncestor(
        string startDirectory)
    {
        var directory = startDirectory;

        while (directory is not null)
        {
            var solution
                = Directory
                    .EnumerateFiles(
                        directory,
                        "*.sln")
                    .OrderBy(
                        path => path,
                        StringComparer.Ordinal)
                    .FirstOrDefault();

            if (solution is not null)
            {
                return solution;
            }

            directory = Path.GetDirectoryName(
                directory);
        }

        return null;
    }
}
