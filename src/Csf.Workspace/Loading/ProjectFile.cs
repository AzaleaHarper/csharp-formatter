using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>A <c>DefineConstants</c> set that applies only under one target framework.</summary>
public sealed record ConditionalDefineConstants(
    IReadOnlyList<string> Constants,
    TargetFramework TargetFramework);

/// <summary>
/// A project's frameworks, symbols, references and files, from MSBuild's evaluation
/// (<see cref="FromEvaluation"/>) or from a shallow read of the <c>.csproj</c> elements
/// (<see cref="Parse"/>), with no imports or conditions, when evaluation is not to be had.
/// </summary>
public sealed partial record ProjectFile(
    IReadOnlyList<string> CompileFiles,
    IReadOnlyList<ConditionalDefineConstants> ConditionalDefineConstants,
    IReadOnlyList<string> DefineConstants,
    bool ImplicitUsingsEnabled,
    IReadOnlyList<string> InternalsVisibleToAssemblies,
    IReadOnlyDictionary<TargetFramework, string> LangVersions,
    NullableContextOptions NullableContextOptions,
    string ProjectFilePath,
    IReadOnlyList<ProjectReferenceEntry> ProjectReferences,
    IReadOnlyList<TargetFramework> TargetFrameworks)
{
    // The rows of SdkDefaultCSharpMajor's table: netstandard2.1 and netcoreapp3.x.
    private const int CSharp8Major
        = 8;

    // net6.0 and newer: the framework's major plus this (net6.0 → 10 … net11.0 → 15).
    private const int CSharpMajorAheadOfNetMajor
        = 4;

    // Everything older or unrecognised, which the compiler spells 7.3.
    private const int LegacyCSharpMajor
        = 7;

    private const string LegacyLanguageVersionText
        = "7.3";

    // net5.0.
    private const int Net5CSharpMajor
        = 9;

    // High enough to permit any feature csf emits: the <LangVersion> aliases latest,
    // latestMajor, preview and default.
    private const int UnboundedCSharpMajor
        = 999;

    private static readonly Version NetStandard21
        = new(
            2,
            1);

    /// <summary>
    /// The assembly's name when the project says it: the evaluated <c>AssemblyName</c>, a
    /// literal <c>&lt;AssemblyName&gt;</c> in the shallow parse, or the file name when the
    /// shallow parse sees a <c>&lt;PackageId&gt;</c> and no <c>&lt;AssemblyName&gt;</c>,
    /// since the restore graph names such a project after its package.
    /// </summary>
    public string? AssemblyName { get; init; }

    // The lowest over the target frameworks: every file compiles under each. No framework,
    // or a LangVersion csf cannot read, is 0, which permits nothing.
    private int EffectiveCSharpMajor
        => TargetFrameworks.Count == 0
            ? 0
            : TargetFrameworks
                .Min(
                    CSharpMajorFor);

    /// <summary>
    /// The C# version every target framework of the project allows, which gates each
    /// version-sensitive rewrite (<see cref="CSharpVersion.Allows"/>).
    /// </summary>
    public CSharpVersion EffectiveCSharpVersion
        => new(
            EffectiveCSharpMajor);

    /// <summary>The path of every <see cref="ProjectReferences"/> entry.</summary>
    public IEnumerable<string> ProjectReferencePaths
        => ProjectReferences
            .Select(
                entry => entry
                    .Path);

    // For MSBuildEvaluator's batch: the monikers of the `<TargetFrameworks>` element the
    // project, or an ancestor Directory.Build.props, declares; null for a single
    // `<TargetFramework>`, for none, and for a `$(...)` value. A hint the batch checks
    // against the evaluation.
    internal static IReadOnlyList<string>? DeclaredTargetFrameworksList(
        string fullProjectPath)
    {
        var projectDocument
            = XDocument
                .Load(
                    fullProjectPath);

        if (DeclaresAnyTargetFramework(
            projectDocument))
        {
            return DeclaredPluralTargetFrameworks(
                projectDocument);
        }

        foreach (var directory in DirectoryWalk
            .Ancestors(
                Path
                    .GetDirectoryName(
                        fullProjectPath)!))
        {
            var propsPath
                = Path
                    .Combine(
                        directory,
                        "Directory.Build.props");

            if (!File
                .Exists(
                    propsPath))
            {
                continue;
            }

            var propsDocument
                = XDocument
                    .Load(
                        propsPath);

            if (DeclaresAnyTargetFramework(
                propsDocument))
            {
                return DeclaredPluralTargetFrameworks(
                    propsDocument);
            }
        }

        return null;
    }

    private static bool DeclaresAnyTargetFramework(
        XDocument xDocument)
        => TargetFrameworkElements(
            xDocument)
            .Any();

    private static string[]? DeclaredPluralTargetFrameworks(
        XDocument xDocument)
    {
        var element
            = ElementsNamed(
                MsBuildProperty.TargetFrameworks,
                xDocument)
                .FirstOrDefault();

        if (element is null)
        {
            return null;
        }

        var monikers
            = SplitList(
                element
                    .Value);

        return monikers.Length > 0
            && monikers
                .All(
                    moniker => !moniker
                        .Contains(
                            '$'))
            ? monikers
            : null;
    }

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
                    .Where(
                        group => group.TargetFramework == targetFramework)
                    .SelectMany(
                        group => group
                            .Constants))
            .Distinct()
            .ToList();

    /// <summary>
    /// The project as MSBuild evaluated it: each framework's symbols as one
    /// <see cref="ConditionalDefineConstants"/> group, the union of the frameworks' files, and
    /// the project-level scalars from the newest resolvable framework, the one
    /// <see cref="ProjectLoader"/> binds every file against.
    /// </summary>
    /// <param name="internalsVisibleToAssemblies">
    /// From the shallow <see cref="Parse"/>: <see cref="MSBuildEvaluator"/> does not request
    /// the <c>&lt;InternalsVisibleTo&gt;</c> items.
    /// </param>
    public static ProjectFile FromEvaluation(
        IReadOnlyList<string> internalsVisibleToAssemblies,
        ProjectEvaluation projectEvaluation)
    {
        var targetFrameworks
            = projectEvaluation
                .TargetFrameworks
                .Select(
                    moniker => new TargetFramework(
                        moniker))
                .ToList();

        var tfmEvaluation
            = NewestResolvableEvaluation(
                projectEvaluation,
                targetFrameworks);

        return new ProjectFile(
            CompileFiles: EvaluatedCompileFiles(
                projectEvaluation),
            ConditionalDefineConstants: EvaluatedConditionalDefineConstants(
                projectEvaluation),
            // Every evaluated set is a framework's own.
            DefineConstants: [],
            ImplicitUsingsEnabled: tfmEvaluation
                .ImplicitUsings,
            InternalsVisibleToAssemblies: internalsVisibleToAssemblies,
            LangVersions: projectEvaluation
                .TfmEvaluations
                .Where(
                    entry => entry
                        .Value
                        .LangVersion is not null)
                .ToDictionary(
                    entry => new TargetFramework(
                        entry
                            .Key),
                    entry => entry
                        .Value
                        .LangVersion!),
            NullableContextOptions: ParseNullableContext(
                tfmEvaluation
                    .Nullable),
            ProjectFilePath: projectEvaluation
                .ProjectFilePath,
            ProjectReferences: EvaluatedProjectReferences(
                projectEvaluation),
            TargetFrameworks: targetFrameworks)
        {
            AssemblyName = tfmEvaluation.AssemblyName,
        };
    }

    // The highest net{N}.{M}, else the first: ProjectLoader's order, so that the scalars
    // read here are those of the compilation it binds every file against. MSBuildEvaluator
    // fails a project with no framework, so the lookup never misses.
    private static TfmEvaluation NewestResolvableEvaluation(
        ProjectEvaluation projectEvaluation,
        IReadOnlyList<TargetFramework> targetFrameworks)
    {
        var primaryTargetFramework
            = targetFrameworks
                .OrderBy(
                    NotResolvableRank)
                .ThenByDescending(
                    targetFramework => targetFramework
                        .NetVersion
                        ?? new Version(
                            0,
                            0))
                .ThenBy(
                    targetFramework => targetFramework
                        .Moniker,
                    StringComparer.Ordinal)
                .First();

        return projectEvaluation
            .TfmEvaluations[primaryTargetFramework.Moniker];
    }

    // As ProjectLoader.NotResolvableTfmRank.
    private static int NotResolvableRank(
        TargetFramework targetFramework)
        => targetFramework
            .NetVersion is null
            ? 1
            : 0;

    // The union: the loader compiles every file under every framework.
    private static List<string> EvaluatedCompileFiles(
        ProjectEvaluation projectEvaluation)
        => projectEvaluation
            .TfmEvaluations
            .Values
            .SelectMany(
                tfmEvaluation => tfmEvaluation
                    .Compile)
            .Distinct(
                StringComparer.Ordinal)
            .OrderBy(
                file => file,
                StringComparer.Ordinal)
            .ToList();

    // The framework symbols (NET8_0) still come from PreprocessorSymbols: an evaluated
    // DefineConstants can omit them.
    private static List<ConditionalDefineConstants> EvaluatedConditionalDefineConstants(
        ProjectEvaluation projectEvaluation)
        => projectEvaluation
            .TfmEvaluations
            .Select(
                pair => new ConditionalDefineConstants(
                    SplitList(
                        pair
                            .Value
                            .DefineConstants)
                        .Distinct()
                        .ToList(),
                    new TargetFramework(
                        pair
                            .Key)))
            .ToList();

    // The union by path, the first occurrence's metadata standing for all: the loader walks
    // references for the project, not per framework.
    private static List<ProjectReferenceEntry> EvaluatedProjectReferences(
        ProjectEvaluation projectEvaluation)
    {
        List<ProjectReferenceEntry> entries
            = new();

        HashSet<string> seenPaths
            = new(
                StringComparer.Ordinal);

        foreach (var tfmEvaluation in projectEvaluation
            .TfmEvaluations
            .Values)
        {
            AddEvaluatedProjectReferences(
                entries,
                seenPaths,
                tfmEvaluation);
        }

        return entries;
    }

    private static void AddEvaluatedProjectReferences(
        List<ProjectReferenceEntry> entries,
        HashSet<string> seenPaths,
        TfmEvaluation tfmEvaluation)
    {
        foreach (var projectReferenceEntry in tfmEvaluation
            .ProjectReferences)
        {
            if (seenPaths
                .Add(
                    projectReferenceEntry
                        .Path))
            {
                entries
                    .Add(
                        projectReferenceEntry);
            }
        }
    }

    /// <summary>
    /// The C# language version <paramref name="targetFramework"/> compiles this project at: its
    /// <see cref="LangVersions"/> entry, else the SDK's default for that framework. csf binds each
    /// target framework's compilation at it, as the compiler does, so code is never read with a
    /// newer version's meaning (C# 14 reads <c>field</c> in an accessor as the property's backing
    /// field, where C# 13 reads a member named <c>field</c>).
    /// </summary>
    public LanguageVersion LanguageVersionFor(
        TargetFramework targetFramework)
    {
        if (!LangVersions
            .TryGetValue(
                targetFramework,
                out var langVersion))
        {
            return SdkDefaultLanguageVersion(
                targetFramework);
        }

        if (LanguageVersionFacts
            .TryParse(
                langVersion
                    .Trim(),
                out var specified))
        {
            return specified
                .MapSpecifiedToEffectiveVersion();
        }

        // A version newer than this Roslyn knows, from a newer SDK, reads at the newest it
        // has; any other value it cannot read, at the framework's default.
        var newest
            = LanguageVersion
                .Latest
                .MapSpecifiedToEffectiveVersion();

        return LangVersionMajor(langVersion) > MajorOf(newest)
            ? newest
            : SdkDefaultLanguageVersion(
                targetFramework);
    }

    // 7 is C# 7.3, and a framework newer than this Roslyn knows compiles at the newest version
    // it has, as the SDK caps it too.
    private static LanguageVersion SdkDefaultLanguageVersion(
        TargetFramework targetFramework)
    {
        var major
            = SdkDefaultCSharpMajor(
                targetFramework);

        return LanguageVersionFacts
            .TryParse(
                major == LegacyCSharpMajor
                    ? LegacyLanguageVersionText
                    : major
                        .ToString(
                            System
                                .Globalization
                                .CultureInfo
                                .InvariantCulture),
                out var version)
            ? version
            : LanguageVersion
                .Latest
                .MapSpecifiedToEffectiveVersion();
    }

    // The SDK's default, as its evaluation reports it.
    private static int SdkDefaultCSharpMajor(
        TargetFramework targetFramework)
    {
        if (targetFramework
                .NetVersion is { } version)
        {
            return version
                .Major switch
            {
                >= 6 => version.Major + CSharpMajorAheadOfNetMajor,
                5 => Net5CSharpMajor,
                _ => LegacyCSharpMajor,
            };
        }

        return targetFramework
            .NetStandardVersion is { } standard
            && standard >= NetStandard21
            || targetFramework
                .NetCoreAppVersion is
            {
                Major: 3
            }
            ? CSharp8Major
            : LegacyCSharpMajor;
    }

    // `default` is the newest major the compiler supports, not the framework's default: a
    // netstandard2.0 project with <LangVersion>default</LangVersion> compiles a file-scoped
    // namespace. A value csf cannot read is 0, which permits nothing.
    private static int LangVersionMajor(
        string langVersion)
    {
        var normalized
            = langVersion
                .Trim()
                .ToLowerInvariant();

        if (normalized is "latest"
            or "latestmajor"
            or "preview"
            or "default")
        {
            return UnboundedCSharpMajor;
        }

        return decimal
            .TryParse(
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
            ? (int)version
            : 0;
    }

    // Roslyn's LanguageVersion enum is major * 100 + minor (CSharp7_3 is 703).
    private static int MajorOf(
        LanguageVersion version)
        => (int)version / 100;

    public static ProjectFile Parse(
        string projectPath)
    {
        var fullProjectPath
            = Path
                .GetFullPath(
                    projectPath);

        // Kept for the run only: the next run a daemon serves reads the project as it is then.
        return RunScope.Active is { } runScope
            ? runScope
                .ParsedProjects
                .GetOrAdd(
                    fullProjectPath,
                    static path => ParseUncached(
                        path))
            : ParseUncached(
                fullProjectPath);
    }

    private static ProjectFile ParseUncached(
        string fullProjectPath)
    {
        var projectDirectory
            = Path
                .GetDirectoryName(
                    fullProjectPath)!;

        var xDocument
            = XDocument
                .Load(
                    fullProjectPath);

        var targetFrameworks
            = TargetFrameworkValues(
                xDocument);

        if (targetFrameworks.Count == 0)
        {
            // MSBuild imports an ancestor Directory.Build.props into every project below it.
            targetFrameworks
                = InheritedTargetFrameworks(
                    projectDirectory);
        }

        var langVersion
            = LangVersionValue(
                xDocument)
                ?? InheritedLangVersion(
                    projectDirectory);

        return new ProjectFile(
            CompileFiles: CompileItems(
                projectDirectory,
                xDocument),
            ConditionalDefineConstants: ConditionalDefineConstantValues(
                xDocument),
            DefineConstants: DefineConstantValues(
                xDocument),
            ImplicitUsingsEnabled: ImplicitUsingsEnabledValue(
                xDocument),
            InternalsVisibleToAssemblies: InternalsVisibleToValues(
                xDocument),
            LangVersions: langVersion is null
                ? new Dictionary<TargetFramework, string>()
                : targetFrameworks
                    .Distinct()
                    .ToDictionary(
                        targetFramework => targetFramework,
                        _ => langVersion),
            NullableContextOptions: NullableContextOptionsValue(
                xDocument),
            ProjectFilePath: fullProjectPath,
            ProjectReferences: ProjectReferenceEntries(
                projectDirectory,
                xDocument),
            TargetFrameworks: targetFrameworks)
        {
            AssemblyName
                = AssemblyNameValue(
                    fullProjectPath,
                    xDocument),
        };
    }

    // The first Directory.Build.props above the project that declares one, as MSBuild
    // imports the first it finds.
    private static List<TargetFramework> InheritedTargetFrameworks(
        string projectDirectory)
    {
        foreach (var directory in DirectoryWalk
            .Ancestors(
                projectDirectory))
        {
            var propsPath
                = Path
                    .Combine(
                        directory,
                        "Directory.Build.props");

            if (!File
                .Exists(
                    propsPath))
            {
                continue;
            }

            var xDocument
                = XDocument
                    .Load(
                        propsPath);

            var targetFrameworks
                = TargetFrameworkValues(
                    xDocument);

            if (targetFrameworks.Count > 0)
            {
                return targetFrameworks;
            }
        }

        return [];
    }

    // A `$(...)` value is dropped: the shallow parse ignores conditions, so a project that
    // selects its frameworks with two condition-guarded elements would yield a phantom
    // `$(LibraryFrameworks)` framework, which sorts first and would be the compilation every
    // file binds against, with no symbols.
    private static List<TargetFramework> TargetFrameworkValues(
        XDocument xDocument)
    {
        return TargetFrameworkElements(
            xDocument)
            .SelectMany(
                element => SplitList(
                    element
                        .Value))
            .Where(
                moniker => !IsPropertyReference(
                    moniker))
            .Select(
                moniker => new TargetFramework(
                    moniker))
            .Distinct()
            .ToList();
    }

    private static IEnumerable<XElement> TargetFrameworkElements(
        XDocument xDocument)
        => ElementsNamed(
            MsBuildProperty.TargetFramework,
            xDocument)
            .Concat(
                ElementsNamed(
                    MsBuildProperty.TargetFrameworks,
                    xDocument));

    // As InheritedTargetFrameworks.
    private static string? InheritedLangVersion(
        string projectDirectory)
    {
        foreach (var directory in DirectoryWalk
            .Ancestors(
                projectDirectory))
        {
            var propsPath
                = Path
                    .Combine(
                        directory,
                        "Directory.Build.props");

            if (!File
                .Exists(
                    propsPath))
            {
                continue;
            }

            if (LangVersionValue(
                    XDocument
                        .Load(
                            propsPath)) is { } langVersion)
            {
                return langVersion;
            }
        }

        return null;
    }

    // The last, as MSBuild's last write wins.
    private static string? LangVersionValue(
        XDocument xDocument)
        => ElementsNamed(
            MsBuildProperty.LangVersion,
            xDocument)
            .Select(
                element => element
                    .Value
                    .Trim())
            .Where(
                value => value.Length > 0)
            .LastOrDefault();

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

        foreach (var compileElement in ElementsNamed(
            "Compile",
            xDocument))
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
                element => element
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
            .Where(
                file => !IsInBuildDirectory(
                    file,
                    projectDirectory))
            .Select(
                Path.GetFullPath)
            .ToHashSet(
                StringComparer.Ordinal);
    }

    private static bool IsInBuildDirectory(
        string path,
        string projectDirectory)
    {
        var separator
            = Path.DirectorySeparatorChar;

        var relativePath
            = Path
                .GetRelativePath(
                    projectDirectory,
                    path);

        return relativePath
            .StartsWith(
                $"obj{separator}",
                StringComparison.Ordinal)
            || relativePath
                .StartsWith(
                    $"bin{separator}",
                    StringComparison.Ordinal);
    }

    private static void ApplyCompileElement(
        XElement compileElement,
        HashSet<string> compileFiles,
        string projectDirectory)
    {
        var include
            = IncludeOf(
                compileElement);

        if (!string
            .IsNullOrEmpty(
                include))
        {
            compileFiles
                .Add(
                    ResolveRelative(
                        projectDirectory,
                        include));
        }

        var remove
            = compileElement
                .Attribute(
                    "Remove")
                ?.Value;

        if (!string
            .IsNullOrEmpty(
                remove))
        {
            RemoveCompileItems(
                compileFiles,
                remove,
                projectDirectory);
        }
    }

    // `<Compile Remove="..." />` may be a glob (`Cases\**\*.cs`, a test project's fixtures);
    // read as a literal path it matched nothing, and the reorder rewrote the fixtures.
    private static void RemoveCompileItems(
        HashSet<string> compileFiles,
        string pattern,
        string projectDirectory)
    {
        if (!ContainsGlob(
            pattern))
        {
            compileFiles
                .Remove(
                    ResolveRelative(
                        projectDirectory,
                        pattern));

            return;
        }

        var regex
            = GlobToRegex(
                ResolveRelative(
                    projectDirectory,
                    pattern));

        compileFiles
            .RemoveWhere(
                regex
                    .IsMatch);
    }

    private static bool ContainsGlob(
        string pattern)
        => pattern
            .Contains(
                '*')
            || pattern
                .Contains(
                    '?');

    // `**` spans directories, `*` a path segment, `?` one character but a separator.
    private static Regex GlobToRegex(
        string rootedPattern)
    {
        StringBuilder stringBuilder
            = new(
                "^");

        for (
            int index = 0;
            index < rootedPattern.Length;
            index++)
        {
            var character
                = rootedPattern[index];

            if (character == '*')
            {
                if (index + 1
                    < rootedPattern
                        .Length
                    && rootedPattern[index + 1] == '*')
                {
                    stringBuilder
                        .Append(
                            ".*");

                    index++;
                }
                else
                {
                    stringBuilder
                        .Append(
                            "[^/\\\\]*");
                }
            }
            else if (character == '?')
            {
                stringBuilder
                    .Append(
                        "[^/\\\\]");
            }
            else
            {
                stringBuilder
                    .Append(
                        Regex
                            .Escape(
                                character
                                    .ToString()));
            }
        }

        stringBuilder
            .Append(
                '$');

        return new Regex(
            stringBuilder
                .ToString());
    }

    private static List<ConditionalDefineConstants> ConditionalDefineConstantValues(
        XDocument xDocument)
    {
        List<ConditionalDefineConstants> groups
            = new();

        foreach (var element in ElementsNamed(
            MsBuildProperty.DefineConstants,
            xDocument))
        {
            var conditionTargetFramework
                = ConditionTargetFramework(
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
                            .Where(
                                constant => !IsPropertyReference(
                                    constant))
                            .Distinct()
                            .ToList(),
                        new TargetFramework(
                            conditionTargetFramework)));
        }

        return groups;
    }

    // From every PropertyGroup with no condition, or one that is not a framework equality.
    private static List<string> DefineConstantValues(
        XDocument xDocument)
        => ElementsNamed(
            MsBuildProperty.DefineConstants,
            xDocument)
            .Where(
                element => ConditionTargetFramework(
                    element) is null)
            .SelectMany(
                element => SplitList(
                    element
                        .Value))
            .Where(
                constant => !IsPropertyReference(
                    constant))
            .Distinct()
            .ToList();

    // `'$(TargetFramework)' == 'net9.0'` on the element or its PropertyGroup; equality only.
    private static string? ConditionTargetFramework(
        XElement defineConstantsElement)
    {
        foreach (var candidate in new[]
            {
                defineConstantsElement,
                defineConstantsElement
                    .Parent,
            })
        {
            var condition
                = candidate
                    ?.Attribute(
                        "Condition")
                    ?.Value;

            if (condition is null)
            {
                continue;
            }

            var match
                = TargetFrameworkConditionRegex()
                    .Match(
                        condition);

            if (match
                .Success)
            {
                return match
                    .Groups[1]
                    .Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"'?\$\(TargetFramework\)'?\s*==\s*'([^']+)'")]
    private static partial Regex TargetFrameworkConditionRegex();

    private static string[] SplitList(
        string value)
    {
        return value
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries
                    | StringSplitOptions.TrimEntries);
    }

    // A `$(Name)` reference where a literal was expected: not a value to read.
    private static bool IsPropertyReference(
        string token)
        => token
            .StartsWith(
                '$');

    // enable | disable | true | false, case ignored; the last wins, as in MSBuild.
    private static bool ImplicitUsingsEnabledValue(
        XDocument xDocument)
    {
        var value
            = ElementsNamed(
                "ImplicitUsings",
                xDocument)
                .Select(
                    element => element
                        .Value
                        .Trim())
                .LastOrDefault();

        return value is not null
            && (value
                .Equals(
                    "enable",
                    StringComparison.OrdinalIgnoreCase)
                || value
                    .Equals(
                        "true",
                        StringComparison.OrdinalIgnoreCase));
    }

    // The `<InternalsVisibleTo Include="X" />` items of this file, which ProjectLoader turns
    // into the attributes the SDK writes to a generated obj/ file csf does not compile. The
    // `<AssemblyAttribute>` form and a Directory.Build.props are not read: a grant not
    // synthesised leaves the internal inaccessible, which the rules take as it is.
    private static List<string> InternalsVisibleToValues(
        XDocument xDocument)
        => ElementsNamed(
            "InternalsVisibleTo",
            xDocument)
            .Select(
                IncludeOf)
            .Where(
                include => !string
                    .IsNullOrEmpty(
                        include))
            .Select(
                include => include!
                    .Trim())
            .Distinct()
            .OrderBy(
                assemblyName => assemblyName,
                StringComparer.Ordinal)
            .ToList();

    // The last wins, as in MSBuild; absent, the project is oblivious, the SDK's default.
    private static NullableContextOptions NullableContextOptionsValue(
        XDocument xDocument)
        => ParseNullableContext(
            ElementsNamed(
                "Nullable",
                xDocument)
                .Select(
                    element => element
                        .Value
                        .Trim())
                .LastOrDefault());

    // A value csf cannot read is Disable: no nullable context the project did not declare.
    private static NullableContextOptions ParseNullableContext(
        string? value)
    {
        var normalized
            = value
                ?.ToLowerInvariant();

        return normalized switch
        {
            "annotations" => NullableContextOptions.Annotations,
            "enable" => NullableContextOptions.Enable,
            "warnings" => NullableContextOptions.Warnings,
            _ => NullableContextOptions.Disable,
        };
    }

    private static List<ProjectReferenceEntry> ProjectReferenceEntries(
        string projectDirectory,
        XDocument xDocument)
    {
        List<ProjectReferenceEntry> entries
            = new();

        HashSet<string> seenPaths
            = new(
                StringComparer.Ordinal);

        foreach (var element in ElementsNamed(
            "ProjectReference",
            xDocument))
        {
            var include
                = IncludeOf(
                    element);

            if (string
                .IsNullOrEmpty(
                    include))
            {
                continue;
            }

            var path
                = ResolveRelative(
                    projectDirectory,
                    include);

            if (!seenPaths
                .Add(
                    path))
            {
                continue;
            }

            entries
                .Add(
                    new ProjectReferenceEntry(
                        Path: path,
                        PrivateAssetsAll: IsPrivateAssetsAll(
                            element),
                        ReferenceOutputAssembly: !IsReferenceOutputAssemblyFalse(
                            element)));
        }

        return entries;
    }

    private static string? IncludeOf(
        XElement item)
        => item
            .Attribute(
                "Include")
            ?.Value;

    private static string ResolveRelative(
        string projectDirectory,
        string relativePath)
    {
        return Path
            .GetFullPath(
                Path
                    .Combine(
                        projectDirectory,
                        relativePath
                            .Replace(
                                '\\',
                                Path.DirectorySeparatorChar)));
    }

    private static bool IsPrivateAssetsAll(
        XElement projectReferenceElement)
        => string
            .Equals(
                ChildOrAttributeValue(
                    projectReferenceElement,
                    "PrivateAssets")
                    ?.Trim(),
                "all",
                StringComparison.OrdinalIgnoreCase);

    private static bool IsReferenceOutputAssemblyFalse(
        XElement projectReferenceElement)
        => string
            .Equals(
                ChildOrAttributeValue(
                    projectReferenceElement,
                    "ReferenceOutputAssembly")
                    ?.Trim(),
                "false",
                StringComparison.OrdinalIgnoreCase);

    // As MSBuild reads item metadata: a nested element or an attribute, the element winning.
    private static string? ChildOrAttributeValue(
        XElement item,
        string name)
        => ElementsNamed(
            name,
            item)
            .Select(
                element => element
                    .Value)
            .FirstOrDefault()
            ?? item
                .Attribute(
                    name)
                ?.Value;

    private static IEnumerable<XElement> ElementsNamed(
        string localName,
        XElement parent)
    {
        return parent
            .Descendants()
            .Where(
                element => element.Name.LocalName == localName);
    }

    // A literal `<AssemblyName>` (the last wins, as in MSBuild); one built from a property
    // stays unknown. A project with a `<PackageId>` and no `<AssemblyName>` keeps the SDK's
    // default, the file name, while the restore graph names it after the package, which
    // would misname the compilation and lose it an [InternalsVisibleTo] grant.
    private static string? AssemblyNameValue(
        string fullProjectPath,
        XDocument xDocument)
    {
        var literal
            = ElementsNamed(
                "AssemblyName",
                xDocument)
                .Select(
                    element => element
                        .Value
                        .Trim())
                .LastOrDefault(
                    value => value.Length > 0);

        if (literal is not null)
        {
            return literal
                .Contains(
                    "$(",
                    StringComparison.Ordinal)
                ? null
                : literal;
        }

        return ElementsNamed(
            "PackageId",
            xDocument)
            .Any()
            ? Path
                .GetFileNameWithoutExtension(
                    fullProjectPath)
            : null;
    }

    private static IEnumerable<XElement> ElementsNamed(
        string localName,
        XDocument xDocument)
    {
        return xDocument
            .Descendants()
            .Where(
                element => element.Name.LocalName == localName);
    }

    private int CSharpMajorFor(
        TargetFramework targetFramework)
        => LangVersions
            .TryGetValue(
                targetFramework,
                out var langVersion)
            ? LangVersionMajor(
                langVersion)
            : SdkDefaultCSharpMajor(
                targetFramework);
}
