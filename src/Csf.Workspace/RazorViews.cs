using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// A signature that keeps its parameter order because the Razor view at <paramref name="ViewPath"/>
/// may call it; <paramref name="Member"/> is the type and the member (<c>Labels.Between</c>).
/// </summary>
public sealed record KeptForView(
    string Member,
    string ViewPath);

/// <summary>
/// A view and the assemblies the code of its project can call, by name; null when csf has no
/// compilation of a project the view belongs to.
/// </summary>
internal sealed record RazorView(
    IReadOnlySet<string>? Assemblies,
    string Path);

/// <summary>
/// The <c>.cshtml</c> and <c>.razor</c> files of the loaded projects. The Razor compiler turns
/// them into C# that calls the project's code, csf neither compiles nor rewrites them, and a
/// call there with two arguments of one type would compile against a sorted signature and pass
/// them the wrong way round. So a signature a view could call keeps its order
/// (<see cref="ViewReferences"/>).
/// </summary>
public static class RazorViews
{
    private static readonly HashSet<string> SkippedFolderNames
        = new(StringComparer.OrdinalIgnoreCase)
        {
            "bin",
            "node_modules",
            "obj",
        };

    // No symbolic link is followed: it could lead back up.
    private static readonly EnumerationOptions InThisFolder
        = new()
        {
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        };

    /// <summary>Whether <paramref name="path"/> is a <c>.cshtml</c> or <c>.razor</c> file.</summary>
    public static bool IsView(
        string path)
        => path.EndsWith(
            ".cshtml",
            StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(
            ".razor",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The views under the folder of every project of <paramref name="workspaceModel"/>, those
    /// csf could not load included, in ordinal order.
    /// </summary>
    internal static IReadOnlyList<RazorView> Of(
        WorkspaceModel workspaceModel)
    {
        SortedSet<string> views
            = new(StringComparer.Ordinal);

        HashSet<string> entered
            = new(StringComparer.Ordinal);

        var folders
            = AssembliesByProjectFolder(workspaceModel);

        Stack<string> pending
            = new(
                folders
                    .Keys
                    .Where(Directory.Exists));

        while (pending.Count > 0)
        {
            var folder
                = pending.Pop();

            if (!entered.Add(folder))
            {
                continue;
            }

            views.UnionWith(
                Directory.EnumerateFiles(
                    folder,
                    "*",
                    InThisFolder)
                    .Where(IsView));

            foreach (var subfolder in Directory.EnumerateDirectories(
                folder,
                "*",
                InThisFolder))
            {
                var name
                    = Path.GetFileName(subfolder);

                if (name[0] != '.'
                    && !SkippedFolderNames.Contains(name))
                {
                    pending.Push(subfolder);
                }
            }
        }

        return views
            .Select(
                view => new RazorView(
                    AssembliesOf(
                        folders,
                        view),
                    view))
            .ToList();
    }

    // What the code of each project folder can call: the assemblies its project's compilations
    // are and reference. Null where a project has none, so nothing can be told.
    private static Dictionary<string, HashSet<string>?> AssembliesByProjectFolder(
        WorkspaceModel workspaceModel)
    {
        var compilations
            = workspaceModel
                .Compilations
                .ToLookup(
                    projectCompilation => projectCompilation
                        .Project
                        .ProjectFilePath,
                    StringComparer.Ordinal);

        Dictionary<string, HashSet<string>?> folders
            = new(StringComparer.Ordinal);

        foreach (var projectPath in (workspaceModel.DeclaredProjects ?? [])
            .Concat(
                workspaceModel
                    .Outcomes
                    .Select(outcome => outcome.Project))
            .Select(project => project.ProjectFilePath)
            .Concat(
                compilations.Select(project => project.Key))
            .Distinct(StringComparer.Ordinal))
        {
            if (Path.GetDirectoryName(projectPath) is not { } folder)
            {
                continue;
            }

            var assemblies
                = compilations[projectPath]
                    .SelectMany(
                        projectCompilation => projectCompilation
                            .Compilation
                            .ReferencedAssemblyNames
                            .Append(
                                projectCompilation
                                    .Compilation
                                    .Assembly
                                    .Identity))
                    .Select(identity => identity.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (!compilations.Contains(projectPath))
            {
                folders[folder]
                    = null;
            }
            else if (!folders.TryGetValue(
                folder,
                out var known))
            {
                folders[folder]
                    = assemblies;
            }
            else
            {
                known?.UnionWith(assemblies);
            }
        }

        return folders;
    }

    // A view belongs to every project whose folder it is under, as the SDK's globs have it.
    private static HashSet<string>? AssembliesOf(
        Dictionary<string, HashSet<string>?> folders,
        string view)
    {
        HashSet<string> assemblies
            = new(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in DirectoryWalk.Ancestors(
            Path.GetDirectoryName(view)!))
        {
            if (!folders.TryGetValue(
                folder,
                out var ofFolder))
            {
                continue;
            }

            if (ofFolder is null)
            {
                return null;
            }

            assemblies.UnionWith(ofFolder);
        }

        return assemblies;
    }

    /// <summary>What each view could call, the aliases of <paramref name="projects"/> followed.</summary>
    internal static IReadOnlyList<(string Path, ViewReferences References)> Read(
        IReadOnlyList<CSharpCompilation> projects,
        IReadOnlyList<RazorView> views)
    {
        if (views.Count == 0)
        {
            return [];
        }

        List<(string Path, ViewReferences References)> read
            = views
                .AsParallel()
                .AsOrdered()
                .Select(
                    view => (view.Path,
                             new ViewReferences(
                                 view.Assemblies,
                                 projects,
                                 TextOf(view.Path))))
                .ToList();

        var treeList
            = projects
                .SelectMany(project => project.SyntaxTrees)
                .ToList();

        var aliasTargets
            = UncompiledCode.AliasTargets(treeList);

        var openStaticTypes
            = GlobalStaticUsings(treeList);

        // `@using static` in an imports file opens the type for the views beside and below it;
        // here for every view.
        foreach (var (_, references) in read)
        {
            openStaticTypes.UnionWith(references.StaticUsings);
        }

        foreach (var (_, references) in read)
        {
            references.NameAliasTargets(aliasTargets);

            references.OpenStaticTypes(openStaticTypes);
        }

        return read;
    }

    // Null for a view that cannot be read.
    private static string? TextOf(
        string view)
    {
        try
        {
            return File.ReadAllText(view);
        }
        catch (Exception exception)
        when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static HashSet<string> GlobalStaticUsings(
        List<SyntaxTree> trees)
        => trees
            .SelectMany(
                tree => ((CompilationUnitSyntax)tree.GetRoot()).Usings)
            .Where(
                usingDirective => usingDirective
                    .GlobalKeyword
                    .IsKind(SyntaxKind.GlobalKeyword)
                    && usingDirective
                        .StaticKeyword
                        .IsKind(SyntaxKind.StaticKeyword))
            .Select(
                usingDirective => usingDirective
                    .NamespaceOrType
                    .GetLastToken()
                    .ValueText)
            .ToHashSet(StringComparer.Ordinal);
}
