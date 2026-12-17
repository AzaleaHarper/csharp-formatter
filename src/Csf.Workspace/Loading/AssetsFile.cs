using System.Text.Json;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>One reference DLL a project compiles against, for one target framework.</summary>
public sealed record AssetsReference(
    string DllPath,
    TargetFramework TargetFramework);

/// <summary>
/// A framework reference (<c>Microsoft.AspNetCore.App</c>, say) the project has at one
/// TFM, explicit or implied by its SDK, as restore recorded it.
/// </summary>
public sealed record FrameworkReferenceUse(
    string Name,
    TargetFramework TargetFramework);

/// <summary>
/// The restore output <c>obj/project.assets.json</c>, read for each TFM's reference DLLs
/// and framework references; NuGet has already resolved the graph transitively. A
/// <c>type: project</c> library is skipped, since a referenced project's source is in the
/// compilation itself.
/// </summary>
public sealed partial record AssetsFile(
    string? AssemblyName,
    IReadOnlyList<FrameworkReferenceUse> FrameworkReferences,
    IReadOnlyList<AssetsReference> References)
{
    private const string CompilePlaceholder
        = "_._";

    private IReadOnlyDictionary<string, string> LibraryPathsById { get; init; }
        = new Dictionary<string, string>(
            StringComparer.Ordinal);

    private IReadOnlyList<string> PackageFolderRoots { get; init; }
        = [];

    /// <summary>
    /// The analyzer assemblies of the project's packages, by name: the generators that run
    /// when the project builds, as far as its packages go.
    /// </summary>
    public IReadOnlyList<string> AnalyzerAssemblyNames { get; init; }
        = [];

    /// <summary>
    /// The errors the restore that wrote this file reported, each as <c>NU1101: message</c>.
    /// NuGet writes the file even when the restore fails, so a project can look restored
    /// while a package is missing from it.
    /// </summary>
    public IReadOnlyList<string> RestoreErrors { get; init; }
        = [];

    public static AssetsFile Parse(
        string assetsJsonPath)
    {
        using var jsonDocument
            = JsonDocument
                .Parse(
                    File
                        .ReadAllBytes(
                            assetsJsonPath));

        var jsonElement
            = jsonDocument
                .RootElement;

        var packageFolders
            = PackageFolders(
                jsonElement);

        var libraryPaths
            = LibraryPaths(
                jsonElement);

        var references
            = CollectReferences(
                libraryPaths,
                packageFolders,
                jsonElement);

        var frameworkReferences
            = CollectFrameworkReferences(
                jsonElement);

        return new AssetsFile(
            AssemblyName: AssemblyNameOrNull(
                jsonElement),
            frameworkReferences,
            references)
        {
            AnalyzerAssemblyNames
                = AnalyzerAssemblyNamesOf(
                    jsonElement),
            LibraryPathsById = libraryPaths,
            PackageFolderRoots = packageFolders,
            RestoreErrors
                = RestoreErrorsOf(
                    jsonElement),
        };
    }

    // A package can be restored into any of the folders (the global cache, an offline
    // fallback feed); the first under which the library exists wins (LibraryRoot).
    private static List<string> PackageFolders(
        JsonElement root)
    {
        List<string> folders
            = new();

        if (!root
            .TryGetProperty(
                "packageFolders",
                out var packageFolders))
        {
            return folders;
        }

        foreach (var folder in packageFolders
            .EnumerateObject())
        {
            folders
                .Add(
                    folder
                        .Name);
        }

        return folders;
    }

    private static Dictionary<string, string> LibraryPaths(
        JsonElement root)
    {
        Dictionary<string, string> paths
            = new(
                StringComparer.Ordinal);

        if (!root
            .TryGetProperty(
                "libraries",
                out var libraries))
        {
            return paths;
        }

        foreach (var libraryProperty in libraries
            .EnumerateObject())
        {
            if (!libraryProperty
                .Value
                .TryGetProperty(
                    "path",
                    out var path))
            {
                continue;
            }

            paths[libraryProperty.Name]
                = path
                    .GetString()
                    ?? string.Empty;
        }

        return paths;
    }

    private static List<AssetsReference> CollectReferences(
        Dictionary<string, string> libraryPaths,
        IReadOnlyList<string> packageFolders,
        JsonElement root)
    {
        List<AssetsReference> references
            = new();

        if (!root
            .TryGetProperty(
                "targets",
                out var targets))
        {
            return references;
        }

        foreach (var targetProperty in targets
            .EnumerateObject())
        {
            TargetFramework targetFramework
                = new(
                    targetProperty
                        .Name);

            CollectTargetReferences(
                libraryPaths,
                packageFolders,
                references,
                targetProperty
                    .Value,
                targetFramework);
        }

        return references;
    }

    private static void CollectTargetReferences(
        Dictionary<string, string> libraryPaths,
        IReadOnlyList<string> packageFolders,
        List<AssetsReference> references,
        JsonElement targetElement,
        TargetFramework targetFramework)
    {
        foreach (var libraryProperty in targetElement
            .EnumerateObject())
        {
            if (!IsPackageLibrary(
                libraryProperty
                    .Value))
            {
                continue;
            }

            if (!libraryPaths
                .TryGetValue(
                    libraryProperty
                        .Name,
                    out var libraryPath))
            {
                continue;
            }

            if (!libraryProperty
                .Value
                .TryGetProperty(
                    "compile",
                    out var compile))
            {
                continue;
            }

            CollectCompileReferences(
                compile,
                libraryPath,
                packageFolders,
                references,
                targetFramework);
        }
    }

    private static bool IsPackageLibrary(
        JsonElement libraryElement)
        => libraryElement
            .TryGetProperty(
                "type",
                out var type)
            && type
                .ValueEquals(
                    "package");

    private static void CollectCompileReferences(
        JsonElement compile,
        string libraryPath,
        IReadOnlyList<string> packageFolders,
        List<AssetsReference> references,
        TargetFramework targetFramework)
    {
        if (compile.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return;
        }

        // Resolved once per library rather than per DLL: every DLL is under the same root.
        var libraryRoot
            = LibraryRoot(
                libraryPath,
                packageFolders);

        foreach (var compileProperty in compile
            .EnumerateObject())
        {
            if (IsPlaceholder(
                compileProperty
                    .Name))
            {
                continue;
            }

            var dllPath
                = ResolveDllPath(
                    compileProperty
                        .Name,
                    libraryRoot);

            references
                .Add(
                    new AssetsReference(
                        dllPath,
                        targetFramework));
        }
    }

    // When no folder holds the library, the first folder's candidate is returned so the
    // DLL paths derived from it fail ProjectLoader's File.Exists filter cleanly.
    private static string LibraryRoot(
        string libraryPath,
        IReadOnlyList<string> packageFolders)
    {
        var normalizedLibraryPath
            = libraryPath
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar);

        string? firstCandidate
            = null;

        foreach (string packageFolder in packageFolders)
        {
            var candidate
                = Path
                    .GetFullPath(
                        Path
                            .Combine(
                                packageFolder,
                                normalizedLibraryPath));

            firstCandidate
                ??= candidate;

            if (Directory
                .Exists(
                    candidate))
            {
                return candidate;
            }
        }

        return firstCandidate
            ?? string.Empty;
    }

    private static bool IsPlaceholder(
        string compileKey)
        => compileKey
            .EndsWith(
                CompilePlaceholder,
                System
                    .StringComparison
                    .Ordinal);

    private static string ResolveDllPath(
        string compileKey,
        string libraryRoot)
    {
        if (libraryRoot.Length == 0)
        {
            return string.Empty;
        }

        var normalizedCompileKey
            = compileKey
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar);

        return Path
            .GetFullPath(
                Path
                    .Combine(
                        libraryRoot,
                        normalizedCompileKey));
    }

    // `project.frameworks.<tfm>.frameworkReferences` holds the implicit references too
    // (Microsoft.NET.Sdk.Web implies Microsoft.AspNetCore.App); without them nothing from
    // those frameworks binds and the reorder leaves every such call unrewritten.
    private static List<FrameworkReferenceUse> CollectFrameworkReferences(
        JsonElement root)
    {
        List<FrameworkReferenceUse> frameworkReferences
            = new();

        if (!root
            .TryGetProperty(
                "project",
                out var project)
            || !project
                .TryGetProperty(
                    "frameworks",
                    out var frameworks))
        {
            return frameworkReferences;
        }

        foreach (var frameworkProperty in frameworks
            .EnumerateObject())
        {
            TargetFramework targetFramework
                = new(
                    frameworkProperty
                        .Name);

            if (!frameworkProperty
                .Value
                .TryGetProperty(
                    "frameworkReferences",
                    out var refs))
            {
                continue;
            }

            foreach (var refProperty in refs
                .EnumerateObject())
            {
                frameworkReferences
                    .Add(
                        new FrameworkReferenceUse(
                            refProperty
                                .Name,
                            targetFramework));
            }
        }

        return frameworkReferences;
    }

    // `project.restore.projectName`: the assembly name MSBuild resolved, which may differ
    // from the file name stem and is what an [InternalsVisibleTo] names.
    private static string? AssemblyNameOrNull(
        JsonElement root)
    {
        if (!root
            .TryGetProperty(
                "project",
                out var project)
            || !project
                .TryGetProperty(
                    "restore",
                    out var restore)
            || !restore
                .TryGetProperty(
                    "projectName",
                    out var projectName))
        {
            return null;
        }

        return projectName
            .GetString();
    }

    // Every `analyzers/dotnet/cs/*.dll` (or `analyzers/dotnet/roslyn4.x/cs/*.dll`) file the
    // `libraries` section lists, by file name, distinct.
    private static List<string> AnalyzerAssemblyNamesOf(
        JsonElement root)
    {
        SortedSet<string> names
            = new(
                StringComparer.OrdinalIgnoreCase);

        if (!root
            .TryGetProperty(
                "libraries",
                out var libraries)
            || libraries.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        foreach (var library in libraries
            .EnumerateObject())
        {
            if (!library
                .Value
                .TryGetProperty(
                    "files",
                    out var files)
                || files.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var file in files
                .EnumerateArray())
            {
                if (file.ValueKind == JsonValueKind.String
                    && AnalyzerDll()
                        .Match(
                            file
                                .GetString()
                                ?? "") is
                    {
                        Success: true
                    } match)
                {
                    names
                        .Add(
                            match
                                .Groups["name"]
                                .Value);
                }
            }
        }

        return names
            .ToList();
    }

    [GeneratedRegex(
        @"^analyzers/dotnet/(?:roslyn\d+(?:\.\d+)*/)?cs/(?<name>[^/]+)\.dll$",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnalyzerDll();

    private static List<string> RestoreErrorsOf(
        JsonElement root)
    {
        List<string> errors
            = new();

        if (!root
            .TryGetProperty(
                "logs",
                out var logs)
            || logs.ValueKind != JsonValueKind.Array)
        {
            return errors;
        }

        foreach (var log in logs
            .EnumerateArray())
        {
            if (!log
                .TryGetProperty(
                    "level",
                    out var level)
                || level.ValueKind != JsonValueKind.String
                || level.GetString() != "Error")
            {
                continue;
            }

            var code
                = StringOrNull(
                    log,
                    "code");

            var message
                = StringOrNull(
                    log,
                    "message");

            errors
                .Add(
                    (
                        code,
                        message) switch
                    {
                        (null, null) => "an error without code or message",
                        (null, _) => message,
                        (_, null) => code,
                        _ => $"{code}: {message}",
                    });
        }

        return errors;
    }

    private static string? StringOrNull(
        JsonElement element,
        string propertyName)
        => element
            .TryGetProperty(
                propertyName,
                out var value)
            && value.ValueKind == JsonValueKind.String
            ? value
                .GetString()
            : null;

    /// <summary>
    /// The folder of the restored package with this id (case-insensitive), or <c>null</c>
    /// when the project has no such package or its folder exists under no package root.
    /// Locates <c>NETStandard.Library</c>, whose <c>build/netstandard2.0/ref</c> folder
    /// carries the real netstandard2.0 reference facade.
    /// </summary>
    public string? ResolvePackageFolder(
        string packageId)
    {
        var libraryPath
            = LibraryPathForId(
                packageId);

        if (libraryPath is null)
        {
            return null;
        }

        var normalizedLibraryPath
            = libraryPath
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar);

        foreach (string packageFolderRoot in PackageFolderRoots)
        {
            var candidate
                = Path
                    .GetFullPath(
                        Path
                            .Combine(
                                packageFolderRoot,
                                normalizedLibraryPath));

            if (Directory
                .Exists(
                    candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private string? LibraryPathForId(
        string packageId)
    {
        foreach (var libraryPathById in LibraryPathsById)
        {
            if (LibraryIdMatches(
                libraryPathById
                    .Key,
                packageId))
            {
                return libraryPathById
                    .Value;
            }
        }

        return null;
    }

    private static bool LibraryIdMatches(
        string libraryKey,
        string packageId)
    {
        var slashIndex
            = libraryKey
                .IndexOf(
                    '/',
                    StringComparison.Ordinal);

        var libraryId
            = slashIndex < 0
                ? libraryKey
                : libraryKey[..slashIndex];

        return string
            .Equals(
                libraryId,
                packageId,
                StringComparison.OrdinalIgnoreCase);
    }
}
