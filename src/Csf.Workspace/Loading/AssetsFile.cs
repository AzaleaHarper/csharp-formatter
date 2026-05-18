using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Csf.Workspace.Loading;

/// <summary>One reference DLL a project compiles against, for one target framework.</summary>
public sealed record AssetsReference(
    string DllPath,
    TargetFramework TargetFramework);

/// <summary>
/// Parses <c>obj/project.assets.json</c> — the <c>dotnet restore</c> output that carries
/// the fully-resolved NuGet dependency graph — into a flat list of per-TFM reference DLL
/// paths. NuGet has already done transitive resolution; this just reads the result.
/// <c>type: project</c> libraries are skipped: a referenced project's source is in the
/// compilation directly, so it needs no metadata reference.
/// </summary>
public sealed record AssetsFile(
    IReadOnlyList<AssetsReference> References)
{
    private const string CompilePlaceholder = "_._";

    public static AssetsFile Parse(
        string assetsJsonPath)
    {
        using var jsonDocument = JsonDocument.Parse(
            File.ReadAllBytes(
                assetsJsonPath));

        var jsonElement
            = jsonDocument
                .RootElement;

        var packageFolder = FirstPackageFolder(
            jsonElement);

        var libraryPaths = LibraryPaths(
            jsonElement);

        var references = CollectReferences(
            libraryPaths,
            packageFolder,
            jsonElement);

        return new AssetsFile(
            references);
    }

    private static string FirstPackageFolder(
        JsonElement root)
    {
        if (!root
            .TryGetProperty(
                "packageFolders",
                out var packageFolders))
        {
            return string.Empty;
        }

        foreach (var folder in packageFolders.EnumerateObject())
        {
            return folder
                .Name;
        }

        return string.Empty;
    }

    private static Dictionary<string, string> LibraryPaths(
        JsonElement root)
    {
        var paths = new Dictionary<string, string>(
            StringComparer.Ordinal);

        if (!root
            .TryGetProperty(
                "libraries",
                out var libraries))
        {
            return paths;
        }

        foreach (var libraryProperty in libraries.EnumerateObject())
        {
            if (!libraryProperty
                .Value
                .TryGetProperty(
                    "path",
                    out var path))
            {
                continue;
            }

            paths[libraryProperty.Name] = path.GetString() ?? string.Empty;
        }

        return paths;
    }

    private static List<AssetsReference> CollectReferences(
        Dictionary<string, string> libraryPaths,
        string packageFolder,
        JsonElement root)
    {
        var references = new List<AssetsReference>();

        if (!root
            .TryGetProperty(
                "targets",
                out var targets))
        {
            return references;
        }

        foreach (var targetProperty in targets.EnumerateObject())
        {
            var targetFramework = new TargetFramework(
                targetProperty
                    .Name);

            CollectTargetReferences(
                libraryPaths,
                packageFolder,
                references,
                targetProperty
                    .Value,
                targetFramework);
        }

        return references;
    }

    private static void CollectTargetReferences(
        Dictionary<string, string> libraryPaths,
        string packageFolder,
        List<AssetsReference> references,
        JsonElement targetElement,
        TargetFramework targetFramework)
    {
        foreach (var libraryProperty in targetElement.EnumerateObject())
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
                packageFolder,
                references,
                targetFramework);
        }
    }

    private static bool IsPackageLibrary(
        JsonElement libraryElement)
        => libraryElement.TryGetProperty("type", out var type) && type.ValueEquals("package");

    private static void CollectCompileReferences(
        JsonElement compile,
        string libraryPath,
        string packageFolder,
        List<AssetsReference> references,
        TargetFramework targetFramework)
    {
        if (compile.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return;
        }

        foreach (var compileProperty in compile.EnumerateObject())
        {
            if (IsPlaceholder(compileProperty.Name))
            {
                continue;
            }

            var dllPath = ResolveAbsolutePath(
                compileProperty
                    .Name,
                libraryPath,
                packageFolder);

            references
                .Add(
                    new AssetsReference(
                    dllPath,
                    targetFramework));
        }
    }

    private static bool IsPlaceholder(
        string compileKey)
        => compileKey
            .EndsWith(
                CompilePlaceholder,
                System
                .StringComparison
                .Ordinal);

    private static string ResolveAbsolutePath(
        string compileKey,
        string libraryPath,
        string packageFolder)
    {
        var normalizedLibraryPath
            = libraryPath
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar);

        var normalizedCompileKey
            = compileKey
                .Replace(
                    '/',
                    Path.DirectorySeparatorChar);

        return Path.GetFullPath(
            Path.Combine(
                packageFolder,
                normalizedLibraryPath,
                normalizedCompileKey));
    }
}
