using System.Text.Json;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>One reference DLL a project compiles against, for one target framework.</summary>
public sealed record AssetsReference(
    string DllPath,
    TargetFramework TargetFramework);

/// <summary>
/// A framework reference (e.g. <c>Microsoft.AspNetCore.App</c>) declared by the project
/// at a particular TFM, sourced from <c>project.frameworks.&lt;tfm&gt;.frameworkReferences</c>
/// — the SDK-implied + explicit framework refs MSBuild has computed.
/// </summary>
public sealed record FrameworkReferenceUse(
    string Name,
    TargetFramework TargetFramework);

/// <summary>
/// Parses <c>obj/project.assets.json</c> — the <c>dotnet restore</c> output that carries
/// the fully-resolved NuGet dependency graph — into a flat list of per-TFM reference DLL
/// paths AND the per-TFM <see cref="FrameworkReferenceUse"/>s the SDK has computed.
/// NuGet has already done transitive resolution; this just reads the result.
/// <c>type: project</c> libraries are skipped: a referenced project's source is in the
/// compilation directly, so it needs no metadata reference.
/// </summary>
public sealed partial record AssetsFile(
    string? AssemblyName,
    IReadOnlyList<FrameworkReferenceUse> FrameworkReferences,
    IReadOnlyList<AssetsReference> References)
{
    private const string CompilePlaceholder
        = "_._";

    // The raw inputs ResolvePackageFolder folds together: the nuget-cache roots and each
    // library's id→relative-path map, exactly as parsed. Kept off the public positional
    // shape (callers consume the resolved folder, not the raw maps) and populated only by
    // Parse — the sole construction site.
    private IReadOnlyDictionary<string, string> LibraryPathsById { get; init; }
        = new Dictionary<string, string>(StringComparer.Ordinal);

    private IReadOnlyList<string> PackageFolderRoots { get; init; }
        = [];

    /// <summary>
    /// The analyzer assemblies of the project's packages, by name (the
    /// <c>analyzers/dotnet/cs</c> files the assets file lists for each library): the
    /// generators that run when the project builds, as far as its packages go (audit GEN,
    /// 2026-12-13).
    /// </summary>
    public IReadOnlyList<string> AnalyzerAssemblyNames { get; init; }
        = [];

    /// <summary>
    /// The errors the restore that wrote this file reported, each as <c>NU1101: message</c>
    /// (the <c>logs</c> entries of level Error). NuGet writes the file even when the restore
    /// fails, so a project looks restored while a package is missing from it (audit RST).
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

    // Every packageFolders entry, in declaration order. A package can be restored
    // into any of them (the global cache, an offline fallback feed); the first
    // folder under which the DLL actually exists wins (see ResolveAbsolutePath).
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
                    folder.Name);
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
                    targetProperty.Name);

            CollectTargetReferences(
                libraryPaths,
                packageFolders,
                references,
                targetProperty.Value,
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
                libraryProperty.Value))
            {
                continue;
            }

            if (!libraryPaths
                .TryGetValue(
                    libraryProperty.Name,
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

        // Resolve the library's home folder once per library — every DLL inside lives
        // under the same root. Without this hoist the loader would Stat (packageFolders
        // × dllCount) times per library; with it, exactly packageFolders times.
        var libraryRoot
            = LibraryRoot(
                libraryPath,
                packageFolders);

        foreach (var compileProperty in compile
                .EnumerateObject())
        {
            if (IsPlaceholder(compileProperty.Name))
            {
                continue;
            }

            var dllPath
                = ResolveDllPath(
                    compileProperty.Name,
                    libraryRoot);

            references
                .Add(
                    new AssetsReference(
                        dllPath,
                        targetFramework));
        }
    }

    // The absolute path of the package folder under which this library is restored —
    // checked once per library, not once per DLL. When no folder contains the library
    // directory, the first folder's candidate is returned so ProjectLoader's
    // File.Exists filter drops any DLL paths derived from it cleanly.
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

            if (Directory.Exists(candidate))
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

    // The SDK records every framework reference (explicit <FrameworkReference>
    // PLUS implicit ones from the project SDK, e.g. Microsoft.NET.Sdk.Web
    // implies Microsoft.AspNetCore.App) under
    // `project.frameworks.<tfm>.frameworkReferences`. Without these csf cannot
    // resolve IServiceCollection extensions (AspNetCore.App.Ref), worker hosting
    // (Microsoft.Extensions.Hosting), Windows Forms, etc. — every chained
    // `.AddInfrastructure(...)` call site stops binding and the pre-pass leaves
    // them unrewritten.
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
                    frameworkProperty.Name);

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
                            refProperty.Name,
                            targetFramework));
            }
        }

        return frameworkReferences;
    }

    // The fully-qualified assembly name MSBuild resolved for this project (e.g.
    // `Company.Product.Evaluator.Test`, not just the filename stem
    // `Evaluator.Test`). Lives at `project.restore.projectName` in
    // assets.json. Used as the CSharpCompilation's assembly name so that
    // [InternalsVisibleTo("X")] declarations match against the consuming
    // compilation's actual MSBuild-resolved name.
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
                            file.GetString() ?? "") is
                    {
                        Success: true
                    } match)
                {
                    names
                        .Add(
                            match.Groups["name"].Value);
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

    // Each `logs` entry of level Error as `CODE: message`; the file's own account of why its
    // restore failed, read whoever ran that restore.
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
    /// The absolute on-disk folder of the restored package whose id (the part before
    /// <c>/</c> in its <c>id/version</c> assets key) equals <paramref name="packageId"/>
    /// (case-insensitive), or <c>null</c> when no such package is present or its folder
    /// exists under none of the <c>packageFolders</c> roots. Joins the library's relative
    /// path against each root and returns the first that exists — pure path joins plus
    /// <see cref="Directory.Exists"/>, AOT-safe. Used to locate the
    /// <c>NETStandard.Library</c> package whose <c>build/netstandard2.0/ref</c> folder
    /// carries the real (unannotated) netstandard2.0 reference facade (#250).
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

            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    // The relative path of the library whose id (before the '/version' suffix) matches
    // packageId case-insensitively, else null. Linear scan — the libraries map is small
    // and ResolvePackageFolder is called at most once per TFM per load.
    private string? LibraryPathForId(
        string packageId)
    {
        foreach (var libraryPathById in LibraryPathsById)
        {
            if (LibraryIdMatches(libraryPathById.Key, packageId))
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
