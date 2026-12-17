namespace Csf.Workspace.Loading;

/// <summary>The project universe for a format run, and the solution it came from (if any).</summary>
public sealed record SolutionScope(
    IReadOnlyList<string> ProjectPaths,
    string? SolutionPath)
{
    /// <summary>
    /// The projects of <see cref="ProjectPaths"/> that the repository scan added (consumers no
    /// solution above the formatted files lists, or that the reference graph does not lead
    /// down to): restoring the solution, or the first project, does not restore them.
    /// </summary>
    public IReadOnlyList<string> AddedByRepositoryScan { get; init; }
        = [];
}

/// <summary>
/// Resolves the file universe the reorder must see: every project that can call a method
/// the reorder changes. It starts from the solutions above the formatted files (<c>.slnx</c>
/// preferred, else <c>.sln</c>) that list the project owning one of them, all of them, so
/// a consumer listed only in an outer solution is seen; with none, from the nearest
/// solution; with no solution at all, from the reachable project graph (the <c>.csproj</c>
/// owning each formatted file plus the transitive closure of its <c>ProjectReference</c>s).
/// Then it adds every project in the repository (the folder holding <c>.git</c>, else the
/// outermost solution's folder) that references one of those, directly or through another
/// project, and the projects that one references: a solution need not list every project
/// that consumes one of its own, and with no solution the reference graph only leads down.
/// </summary>
public static class SolutionLocator
{
    private static readonly HashSet<string> SkippedFolderNames
        = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "bin",
            "node_modules",
            "obj",
        };

    public static SolutionScope Locate(
        IReadOnlyList<string> formattedFiles)
    {
        var directories
            = formattedFiles
                .Select(
                    file => Path
                        .GetDirectoryName(
                            Path
                                .GetFullPath(
                                    file)))
                .OfType<string>()
                .Distinct(
                    StringComparer.Ordinal)
                .ToList();

        FolderLookups folders
            = new();

        var scope
            = SolutionsListingAnOwner(
                directories,
                folders)
                ?? NearestSolutionScope(
                    folders,
                    formattedFiles)
                ?? new SolutionScope(
                    ReachableProjectGraph(
                        folders,
                        formattedFiles),
                    SolutionPath: null);

        return WithEveryProjectThatCanCallIn(
            directories,
            folders,
            scope);
    }

    // The solutions above the formatted files that list the project owning one of them,
    // outermost first, and the projects of all of them: the nearest such solution alone hid
    // the consumers listed only in an outer one (a folder with its own narrow .slnx). Null
    // when no solution above lists an owner.
    private static SolutionScope? SolutionsListingAnOwner(
        IReadOnlyList<string> directories,
        FolderLookups folders)
    {
        var owners
            = directories
                .Select(
                    directory => OwningProject(
                        folders,
                        directory))
                .OfType<string>()
                .ToHashSet(
                    StringComparer.Ordinal);

        if (owners.Count == 0)
        {
            return null;
        }

        var listing
            = directories
                .SelectMany(
                    directory => DirectoryWalk
                        .Ancestors(
                            directory)
                        .Select(
                            folders
                                .SolutionIn))
                .OfType<string>()
                .Distinct(
                    StringComparer.Ordinal)
                .Select(
                    solutionPath => (
                        Path: solutionPath,
                        Projects: ProjectPathsOrNone(
                            solutionPath)))
                .Where(
                    solution => solution
                        .Projects
                        .Any(
                            owners
                                .Contains))
                .OrderBy(
                    solution => DirectoryDepth(
                        solution
                            .Path))
                .ThenBy(
                    solution => solution
                        .Path,
                    StringComparer.Ordinal)
                .ToList();

        if (listing.Count == 0)
        {
            return null;
        }

        return new SolutionScope(
            listing
                .SelectMany(
                    solution => solution
                        .Projects)
                .Distinct(
                    StringComparer.Ordinal)
                .ToList(),
            listing[0]
                .Path);
    }

    // A solution csf cannot read lists nothing here, as an unreadable project is skipped.
    private static IReadOnlyList<string> ProjectPathsOrNone(
        string solutionPath)
    {
        try
        {
            return SolutionFile
                .ProjectPaths(
                    solutionPath);
        }
        catch (Exception exception)
        when (exception is IOException
            or System.Xml.XmlException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            return [];
        }
    }

    // A solution that lists no project (new, or emptied) does not stand for the projects
    // below it: with it the scope was empty and every file formatted without type
    // information, in silence; the reachable project graph answers instead.
    private static SolutionScope? NearestSolutionScope(
        FolderLookups folders,
        IReadOnlyList<string> formattedFiles)
        => NearestSolution(
            folders,
            formattedFiles) is { } solutionPath
            && SolutionFile
                .ProjectPaths(
                    solutionPath) is
            {
                Count: > 0
            } projectPaths
            ? new SolutionScope(
                projectPaths,
                solutionPath)
            : null;

    private static string? NearestSolution(
        FolderLookups folders,
        IReadOnlyList<string> formattedFiles)
        => formattedFiles
            .Select(
                file => Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                file)))
            .OfType<string>()
            .Select(
                directory => SolutionInAncestor(
                    folders,
                    directory))
            .OfType<string>()
            .Distinct()
        // The outermost: a subtree's own narrow solution would drop the projects owning
        // files elsewhere in the scope.
            .OrderBy(
                DirectoryDepth)
            .FirstOrDefault();

    private static string? SolutionInAncestor(
        FolderLookups folders,
        string startDirectory)
        => DirectoryWalk
            .Ancestors(
                startDirectory)
            .Select(
                folders
                    .SolutionIn)
            .OfType<string>()
            .FirstOrDefault();

    private static int DirectoryDepth(
        string path)
        => Path
            .GetDirectoryName(
                path)!
            .Count(
                character => character == Path.DirectorySeparatorChar);

    private static List<string> ReachableProjectGraph(
        FolderLookups folders,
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
                folders,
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
        FolderLookups folders,
        Queue<string> pending)
    {
        var owningProject
            = OwningProject(
                folders,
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
        FolderLookups folders,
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
                folders
                    .ProjectIn)
            .OfType<string>()
            .FirstOrDefault();
    }

    private static void DrainProjectGraph(
        HashSet<string> graph,
        Queue<string> pending)
    {
        // Every path dequeued, parsed or not, or a cycle of references would spin.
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
                // Said here, where each project is met once.
                Console
                    .Error
                    .WriteLine(
                        $"csf: {Path
                            .GetFileName(
                                projectPath)} could not be read ({exception.Message}); the project is left out and its files are formatted without type information");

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

    // The scope plus every project in the repository connected to it by project references,
    // in either direction: a project that references one in the scope can call into it (and
    // so into one the scope's projects reference), and the projects such a consumer
    // references are loaded with it, so their own consumers count too. A run with no project
    // (file-only) stays as it is.
    private static SolutionScope WithEveryProjectThatCanCallIn(
        IReadOnlyList<string> directories,
        FolderLookups folders,
        SolutionScope scope)
    {
        if (scope.ProjectPaths.Count == 0
            || RepositoryRoots(
                directories,
                folders,
                scope
                    .SolutionPath) is not
            {
                Count: > 0
            } roots)
        {
            return scope;
        }

        var referencesByProject
            = ReferencesByProject(
                roots
                    .SelectMany(
                        ProjectsUnder)
                    .Concat(
                        scope
                            .ProjectPaths));

        var connected
            = ConnectedProjects(
                referencesByProject,
                scope
                    .ProjectPaths);

        var known
            = scope
                .ProjectPaths
                .ToHashSet(
                    StringComparer.Ordinal);

        var added
            = connected
                .Where(
                    project => !known
                        .Contains(
                            project))
                .OrderBy(
                    project => project,
                    StringComparer.Ordinal)
                .ToList();

        return added.Count == 0
            ? scope
            : scope with
            {
                AddedByRepositoryScan = added,
                ProjectPaths =
                [
                    ..scope
                        .ProjectPaths,
                    ..added
                ],
            };
    }

    // The folder holding .git above each formatted file (a work tree or a submodule may hold
    // a .git file); with none, the solution's folder; with neither, nothing to search.
    private static List<string>? RepositoryRoots(
        IReadOnlyList<string> directories,
        FolderLookups folders,
        string? solutionPath)
    {
        var roots
            = directories
                .Select(
                    directory => DirectoryWalk
                        .Ancestors(
                            directory)
                        .FirstOrDefault(
                            folders
                                .HoldsGit))
                .OfType<string>()
                .Distinct(
                    StringComparer.Ordinal)
                .ToList();

        if (roots.Count > 0)
        {
            return roots;
        }

        return solutionPath is not null
            ? [
                Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                solutionPath))!
            ]
            : null;
    }

    // Each project's ProjectReference paths, from the shallow parse. A project csf cannot
    // parse is left out, as the reachable-graph walk leaves it out.
    private static Dictionary<string, IReadOnlyList<string>> ReferencesByProject(
        IEnumerable<string> projectPaths)
    {
        Dictionary<string, IReadOnlyList<string>> referencesByProject
            = new(
                StringComparer.Ordinal);

        foreach (var projectPath in projectPaths)
        {
            if (referencesByProject
                .ContainsKey(
                    projectPath)
                || !File
                    .Exists(
                        projectPath))
            {
                continue;
            }

            try
            {
                referencesByProject[projectPath]
                    = ProjectFile
                        .Parse(
                            projectPath)
                        .ProjectReferencePaths
                        .ToList();
            }
            catch (Exception exception)
            when (exception is IOException
                or System.Xml.XmlException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }

        return referencesByProject;
    }

    // Every .csproj under a folder, outside build output, hidden folders and linked folders
    // (a link back into the tree would list a project twice under another path).
    private static IEnumerable<string> ProjectsUnder(
        string root)
    {
        Stack<string> pending
            = new();

        pending
            .Push(
                root);

        while (pending.Count > 0)
        {
            var directory
                = pending
                    .Pop();

            IEnumerable<string> projects;

            IEnumerable<string> subdirectories;

            try
            {
                projects
                    = Directory
                        .EnumerateFiles(
                            directory,
                            "*.csproj")
                        .ToList();

                subdirectories
                    = Directory
                        .EnumerateDirectories(
                            directory)
                        .ToList();
            }
            catch (Exception exception)
            when (exception is IOException
                or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var project in projects)
            {
                yield return Path
                    .GetFullPath(
                        project);
            }

            foreach (var subdirectory in subdirectories)
            {
                var name
                    = Path
                        .GetFileName(
                            subdirectory);

                if (name
                    .StartsWith(
                        '.')
                    || SkippedFolderNames
                        .Contains(
                            name)
                    || new DirectoryInfo(
                        subdirectory)
                        .LinkTarget is not null)
                {
                    continue;
                }

                pending
                    .Push(
                        subdirectory);
            }
        }
    }

    // The projects reachable from the scope over references in either direction.
    private static HashSet<string> ConnectedProjects(
        Dictionary<string, IReadOnlyList<string>> referencesByProject,
        IReadOnlyList<string> scopeProjects)
    {
        Dictionary<string, List<string>> neighbours
            = new(
                StringComparer.Ordinal);

        foreach (var (project, references) in referencesByProject)
        {
            foreach (var reference in references)
            {
                if (!referencesByProject
                    .ContainsKey(
                        reference))
                {
                    continue;
                }

                NeighboursOf(
                    neighbours,
                    project)
                    .Add(
                        reference);

                NeighboursOf(
                    neighbours,
                    reference)
                    .Add(
                        project);
            }
        }

        HashSet<string> connected
            = new(
                StringComparer.Ordinal);

        Queue<string> pending
            = new(
                scopeProjects);

        while (pending.Count > 0)
        {
            var project
                = pending
                    .Dequeue();

            if (!connected
                .Add(
                    project))
            {
                continue;
            }

            foreach (var neighbour in neighbours
                .GetValueOrDefault(
                    project)
                ?? [])
            {
                pending
                    .Enqueue(
                        neighbour);
            }
        }

        return connected;
    }

    private static List<string> NeighboursOf(
        Dictionary<string, List<string>> neighbours,
        string project)
    {
        if (!neighbours
            .TryGetValue(
                project,
                out var list))
        {
            list
                = new();

            neighbours[project]
                = list;
        }

        return list;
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

    // `.slnx` over a co-located `.sln`: a repository mid-migration carries both. Matched on the
    // exact extension because a `*.sln` glob also matches `.slnx` on some platforms.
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
                path => Path
                    .GetExtension(
                        path)
                    .Equals(
                        extension,
                        StringComparison.OrdinalIgnoreCase))
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .FirstOrDefault();

    // Each folder is listed once per Locate call: the walks up from every formatted file meet
    // in the same ancestors, and one can be a folder such as /tmp with tens of thousands of
    // entries. Listed once per file, that took 17 s of project loading for a 300-file project;
    // once per call, 0.6 s.
    private sealed class FolderLookups
    {
        private readonly Dictionary<string, bool> _holdsGit
            = new(
                StringComparer.Ordinal);

        private readonly Dictionary<string, string?> _projectIn
            = new(
                StringComparer.Ordinal);

        private readonly Dictionary<string, string?> _solutionIn
            = new(
                StringComparer.Ordinal);

        public bool HoldsGit(
            string directory)
        {
            if (!_holdsGit
                .TryGetValue(
                    directory,
                    out var holdsGit))
            {
                var git
                    = Path
                        .Combine(
                            directory,
                            ".git");

                holdsGit
                    = Directory
                        .Exists(
                            git)
                        || File
                            .Exists(
                                git);

                _holdsGit[directory]
                    = holdsGit;
            }

            return holdsGit;
        }

        public string? ProjectIn(
            string directory)
        {
            if (!_projectIn
                .TryGetValue(
                    directory,
                    out var project))
            {
                project
                    = FirstCsprojIn(
                        directory);

                _projectIn[directory]
                    = project;
            }

            return project;
        }

        public string? SolutionIn(
            string directory)
        {
            if (!_solutionIn
                .TryGetValue(
                    directory,
                    out var solution))
            {
                solution
                    = FirstSolutionIn(
                        directory);

                _solutionIn[directory]
                    = solution;
            }

            return solution;
        }
    }
}
