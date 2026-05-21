using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Csf.Workspace.Loading;

/// <summary>A <c>DefineConstants</c> set that applies only under one target framework.</summary>
public sealed record ConditionalDefineConstants(
    IReadOnlyList<string> Constants,
    TargetFramework TargetFramework);

/// <summary>
/// A parsed SDK-style <c>.csproj</c>: its target framework(s), <c>DefineConstants</c>,
/// project references, and the <c>.cs</c> files it compiles. This is a deliberately
/// shallow parse — no MSBuild evaluation, no imported props, no conditions. It reads
/// element values directly via <see cref="XDocument"/>.
/// </summary>
public sealed partial record ProjectFile(
    IReadOnlyList<string> CompileFiles,
    IReadOnlyList<ConditionalDefineConstants> ConditionalDefineConstants,
    IReadOnlyList<string> DefineConstants,
    string? LangVersion,
    string ProjectFilePath,
    IReadOnlyList<string> ProjectReferencePaths,
    IReadOnlyList<TargetFramework> TargetFrameworks)
{
    // Lives for the whole process lifetime and is never invalidated — correct for a single
    // CLI run where project files do not change mid-run, but unsuitable for a future
    // long-lived daemon/watch mode (which would need per-file invalidation).
    private static readonly ConcurrentDictionary<string, ProjectFile> ParseCache = new(
        StringComparer.Ordinal);

    /// <summary>
    /// Whether this project's effective C# language version is C# 10 or later —
    /// the version that introduced file-scoped namespaces (<c>namespace X;</c>).
    /// A formatter that upgrades block namespaces to file-scoped form MUST NOT
    /// do so when this is false, or the output fails to compile (CS8370) under
    /// the project's real language version. Determined from the explicit
    /// <c>&lt;LangVersion&gt;</c> when present, else inferred from the SDK
    /// default of the LOWEST target framework (a multi-targeting project must
    /// compile every file under EVERY target, so the minimum wins).
    /// </summary>
    public bool AllowsFileScopedNamespaces
        => LangVersion is not null
            ? LangVersionAllowsFileScopedNamespaces(
                LangVersion)
            : TargetFrameworks.Count > 0 && TargetFrameworks.All(TargetFrameworkDefaultsToCSharp10OrLater);

    /// <summary>
    /// The preprocessor constants in effect for <paramref name="targetFramework"/>:
    /// the unconditional <see cref="DefineConstants"/> plus every
    /// <see cref="ConditionalDefineConstants"/> group whose condition matches.
    /// </summary>
    public IReadOnlyList<string> DefineConstantsFor(
        TargetFramework targetFramework)
        => DefineConstants
            .Concat(
                ConditionalDefineConstants
                .Where(group => group.TargetFramework == targetFramework)
                .SelectMany(
                    group =>
                    group
                        .Constants))
            .Distinct()
            .ToList();

    public static ProjectFile Parse(
        string projectPath)
    {
        var fullProjectPath = Path.GetFullPath(
            projectPath);

        return ParseCache
            .GetOrAdd(
                fullProjectPath,
                static path => ParseUncached(path));
    }

    private static ProjectFile ParseUncached(
        string fullProjectPath)
    {
        var projectDirectory = Path.GetDirectoryName(
            fullProjectPath)!;

        var xDocument = XDocument.Load(
            fullProjectPath);

        var targetFrameworks = TargetFrameworkValues(
            xDocument);

        if (targetFrameworks.Count == 0)
        {
            // The .csproj inherits TargetFramework from an ancestor
            // Directory.Build.props (MSBuild's implicit-import rule). Walk up
            // looking for the first one that declares one. Without this csf
            // would silently skip every project whose TFM lives in a parent
            // .props file (the typical layout in csf's own self-load case).
            targetFrameworks = InheritedTargetFrameworks(
                projectDirectory);
        }

        return new ProjectFile(
            CompileFiles: CompileItems(
                projectDirectory,
                xDocument),
            ConditionalDefineConstants: ConditionalDefineConstantValues(
                xDocument),
            DefineConstants: DefineConstantValues(
                xDocument),
            LangVersion: LangVersionValue(
                xDocument),
            ProjectFilePath: fullProjectPath,
            ProjectReferencePaths: ProjectReferences(
                projectDirectory,
                xDocument),
            TargetFrameworks: targetFrameworks);
    }

    private static List<TargetFramework> TargetFrameworkValues(
        XDocument xDocument)
    {
        return ElementsNamed(
            "TargetFramework",
            xDocument)
            .Concat(
                ElementsNamed(
                "TargetFrameworks",
                xDocument))
            .SelectMany(element => SplitList(element.Value))
            .Select(moniker => new TargetFramework(moniker))
            .Distinct()
            .ToList();
    }

    private static IEnumerable<XElement> ElementsNamed(
        string localName,
        XDocument xDocument)
    {
        return xDocument
            .Descendants()
            .Where(element => element.Name.LocalName == localName);
    }

    // One ConditionalDefineConstants per DefineConstants element whose enclosing
    // PropertyGroup (or own element) carries a `'$(TargetFramework)' == 'xxx'`
    // condition.
    private static List<ConditionalDefineConstants> ConditionalDefineConstantValues(
        XDocument xDocument)
    {
        var groups = new List<ConditionalDefineConstants>();

        foreach (var element in ElementsNamed("DefineConstants", xDocument))
        {
            var conditionTargetFramework = ConditionTargetFramework(
                element);

            if (conditionTargetFramework is null)
            {
                continue;
            }

            groups
                .Add(
                    new ConditionalDefineConstants(
                    SplitList(
                        element
                            .Value)
                        .Where(constant => !constant.StartsWith('$'))
                        .Distinct()
                        .ToList(),
                    new TargetFramework(
                        conditionTargetFramework)));
        }

        return groups;
    }

    // The DefineConstants of every PropertyGroup that has no Condition, or whose
    // Condition is not a TFM equality. `$(...)`-valued tokens (e.g. the inherited
    // `$(DefineConstants)`) are MSBuild references, not literal symbols — dropped.
    private static List<string> DefineConstantValues(
        XDocument xDocument)
        => ElementsNamed(
            "DefineConstants",
            xDocument)
            .Where(element => ConditionTargetFramework(element)is null)
            .SelectMany(element => SplitList(element.Value))
            .Where(constant => !constant.StartsWith('$'))
            .Distinct()
            .ToList();

    // The last <LangVersion> element value, or null when none is declared.
    // "Last" mirrors MSBuild's last-write-wins property semantics; a shallow
    // read is enough for the file-scoped-namespace gate, which only needs to
    // distinguish "explicitly &lt; C# 10" from "&gt;= C# 10 or unset".
    private static string? LangVersionValue(
        XDocument xDocument)
        => ElementsNamed(
            "LangVersion",
            xDocument)
            .Select(
                element =>
                element
                    .Value
                    .Trim())
            .Where(value => value.Length > 0)
            .LastOrDefault();

    private static void ApplyCompileElement(
        XElement compileElement,
        HashSet<string> compileFiles,
        string projectDirectory)
    {
        var include = compileElement
            .Attribute(
                "Include")?.Value;

        if (!string.IsNullOrEmpty(
            include))
        {
            compileFiles
                .Add(
                    ResolveRelative(
                    projectDirectory,
                    include));
        }

        var remove = compileElement
            .Attribute(
                "Remove")?.Value;

        if (!string.IsNullOrEmpty(
            remove))
        {
            compileFiles
                .Remove(
                    ResolveRelative(
                    projectDirectory,
                    remove));
        }
    }

    private static string ResolveRelative(
        string projectDirectory,
        string relativePath)
    {
        return Path.GetFullPath(
            Path.Combine(
                projectDirectory,
                relativePath
                    .Replace(
                        '\\',
                        Path.DirectorySeparatorChar)));
    }

    private static List<string> CompileItems(
        string projectDirectory,
        XDocument xDocument)
    {
        var compileFiles
            = DefaultCompileItemsEnabled(
                xDocument)
                ? DefaultCompileGlob(
                    projectDirectory)
                : [];

        foreach (var compileElement in ElementsNamed("Compile", xDocument))
        {
            ApplyCompileElement(
                compileElement,
                compileFiles,
                projectDirectory);
        }

        return compileFiles
            .OrderBy(
                file => file,
                StringComparer.Ordinal)
            .ToList();
    }

    private static bool DefaultCompileItemsEnabled(
        XDocument xDocument)
    {
        return !ElementsNamed(
            "EnableDefaultCompileItems",
            xDocument)
            .Any(
                element =>
                element
                    .Value
                    .Equals(
                        "false",
                        StringComparison.OrdinalIgnoreCase));
    }

    private static HashSet<string> DefaultCompileGlob(
        string projectDirectory)
    {
        return Directory
            .EnumerateFiles(
                projectDirectory,
                "*.cs",
                SearchOption.AllDirectories)
            .Where(file => !IsInBuildDirectory(file, projectDirectory))
            .Select(
                Path.GetFullPath)
            .ToHashSet(
                StringComparer.Ordinal);
    }

    // The TFM named by a `'$(TargetFramework)' == 'net9.0'` condition on the element
    // or its parent PropertyGroup, else null. Tolerates single/double quotes and
    // surrounding whitespace; only `==` equality is understood (no negation, no `Or`).
    private static string? ConditionTargetFramework(
        XElement defineConstantsElement)
    {
        foreach (var candidate in new[]
{
    defineConstantsElement,
    defineConstantsElement.Parent,
})
        {
            var condition = candidate?.Attribute("Condition")?.Value;

            if (condition is null)
            {
                continue;
            }

            var match
                = TargetFrameworkConditionRegex()
                    .Match(
                        condition);

            if (match.Success)
            {
                return match
                    .Groups[1]
                    .Value;
            }
        }

        return null;
    }

    [GeneratedRegex(
        @"'?\$\(TargetFramework\)'?\s*==\s*'([^']+)'")]
    private static partial Regex TargetFrameworkConditionRegex();

    // Walks up from <paramref name="projectDirectory"/> reading the first
    // Directory.Build.props that declares one or more TargetFramework(s). MSBuild
    // imports the first Directory.Build.props it finds; csf adopts the same rule.
    // Returns an empty list when no ancestor declares any.
    private static List<TargetFramework> InheritedTargetFrameworks(
        string projectDirectory)
    {
        foreach (var directory in DirectoryWalk.Ancestors(projectDirectory))
        {
            var propsPath = Path.Combine(
                directory,
                "Directory.Build.props");

            if (!File.Exists(
                propsPath))
            {
                continue;
            }

            var xDocument = XDocument.Load(
                propsPath);

            var targetFrameworks = TargetFrameworkValues(
                xDocument);

            if (targetFrameworks.Count > 0)
            {
                return targetFrameworks;
            }
        }

        return [];
    }

    private static bool IsInBuildDirectory(
        string path,
        string projectDirectory)
    {
        var separator = Path.DirectorySeparatorChar;

        var relativePath = Path.GetRelativePath(
            projectDirectory,
            path);

        return relativePath.StartsWith($"obj{separator}", StringComparison.Ordinal) || relativePath.StartsWith($"bin{separator}", StringComparison.Ordinal);
    }

    // Maps the explicit <LangVersion> string to "supports file-scoped
    // namespaces". Numeric forms (10, 10.0, 11, 12, 13) compare against 10;
    // the SDK aliases latest / latestMajor / preview always do; default and
    // any unrecognized value fall back to "no" so the formatter stays
    // conservative (never upgrade syntax the compiler might reject).
    private static bool LangVersionAllowsFileScopedNamespaces(
        string langVersion)
    {
        var normalized
            = langVersion
                .Trim()
                .ToLowerInvariant();

        if (normalized is "latest"
            or "latestmajor"
            or "preview")
        {
            return true;
        }

        return decimal.TryParse(
            normalized,
            System
                .Globalization
                .NumberStyles
                .Number,
            System
                .Globalization
                .CultureInfo
                .InvariantCulture,
            out var version)
            && version >= 10m;
    }

    private static List<string> ProjectReferences(
        string projectDirectory,
        XDocument xDocument)
    {
        return ElementsNamed(
            "ProjectReference",
            xDocument)
            .Select(element => element.Attribute("Include")?.Value)
            .Where(include => !string.IsNullOrEmpty(include))
            .Select(include => ResolveRelative(projectDirectory, include!))
            .Distinct()
            .ToList();
    }

    private static string[] SplitList(
        string value)
    {
        return value
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // C# 10 (file-scoped namespaces) is the SDK default for net6.0 and later.
    // Earlier .NET (net5.0 → C# 9), .NET Framework / netstandard (→ C# 7.3),
    // and any moniker without a parseable net{N}.{M} version default lower.
    private static bool TargetFrameworkDefaultsToCSharp10OrLater(
        TargetFramework targetFramework)
        => targetFramework.NetVersion is { Major: >= 6 };
}
