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
/// A parsed SDK-style <c>.csproj</c>: its target framework(s), <c>DefineConstants</c>,
/// project references, and the <c>.cs</c> files it compiles. This is a deliberately
/// shallow parse — no MSBuild evaluation, no imported props, no conditions. It reads
/// element values directly via <see cref="XDocument"/>.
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
    // The SDK's default C# major table (SdkDefaultCSharpMajor), one constant per row: this is
    // the row for netstandard2.1 and netcoreapp3.x.
    private const int CSharp8Major
        = 8;

    // The table's row for net6.0 and newer: the framework's major plus this (net6.0 → 10 …
    // net11.0 → 15).
    private const int CSharpMajorAheadOfNetMajor
        = 4;

    // The table's row for everything older or unrecognised, which the compiler spells as 7.3.
    private const int LegacyCSharpMajor
        = 7;

    private const string LegacyLanguageVersionText
        = "7.3";

    // The table's row for net5.0.
    private const int Net5CSharpMajor
        = 9;

    // An effective C# major high enough to permit any feature csf emits, used
    // for the <LangVersion> aliases latest / latestMajor / preview / default.
    private const int UnboundedCSharpMajor
        = 999;

    private static readonly Version NetStandard21
        = new(
            2,
            1);

    /// <summary>
    /// The assembly's name when the project says it: the evaluated <c>AssemblyName</c>, or a
    /// literal <c>&lt;AssemblyName&gt;</c> in the shallow parse, or the file name when the
    /// shallow parse sees a <c>&lt;PackageId&gt;</c> and no <c>&lt;AssemblyName&gt;</c>. Null
    /// when nothing says. The restore graph names a project after its PackageId when one is
    /// set, so the assets file's name is not the assembly's (audit PKG, 2026-12-13).
    /// </summary>
    public string? AssemblyName { get; init; }

    // The project's effective C# major version: the LOWEST over its target frameworks of
    // each one's own version (a multi-targeting project compiles every file under EVERY
    // target, so the minimum wins). No target framework, or an unparseable LangVersion → 0,
    // keeping the formatter conservative — it never emits syntax the compiler might reject.
    private int EffectiveCSharpMajor
        => TargetFrameworks.Count == 0
            ? 0
            : TargetFrameworks
                .Min(
                    CSharpMajorFor);

    /// <summary>
    /// This project's effective C# language version as a value object. Query it with
    /// <see cref="CSharpVersion.Allows"/> to gate a version-sensitive rewrite; the
    /// per-feature minimum versions live on <see cref="CSharpVersion"/>. Emitting a
    /// feature the version disallows fails to compile under the project's real version
    /// (e.g. file-scoped namespaces need C# 10, else CS8370).
    /// </summary>
    public CSharpVersion EffectiveCSharpVersion
        => new(
            EffectiveCSharpMajor);

    /// <summary>
    /// The plain file paths of every <see cref="ProjectReferences"/> entry. Provided as a
    /// convenience for consumers (e.g. <see cref="SolutionLocator"/>) that only need to
    /// walk the reference graph and don't care about per-edge <c>PrivateAssets</c>
    /// metadata.
    /// </summary>
    public IEnumerable<string> ProjectReferencePaths
        => ProjectReferences
            .Select(entry => entry.Path);

    // For MSBuildEvaluator's batch: the monikers of the `<TargetFrameworks>` element (the plural,
    // cross-targeting form) the project declares, or an ancestor Directory.Build.props declares
    // when the project names no framework itself; null for a single `<TargetFramework>`, when
    // nothing is declared, and when a value is a `$(...)` token. A hint only: the evaluation
    // reports the truth and the batch checks it against this.
    internal static IReadOnlyList<string>? DeclaredTargetFrameworksList(
        string fullProjectPath)
    {
        var projectDocument
            = XDocument
                .Load(
                    fullProjectPath);

        if (DeclaresAnyTargetFramework(projectDocument))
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

            if (DeclaresAnyTargetFramework(propsDocument))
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
                element.Value);

        return monikers.Length > 0
            && monikers
                .All(
                    moniker =>
                        !moniker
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
                    .Where(group => group.TargetFramework == targetFramework)
                    .SelectMany(group => group.Constants))
            .Distinct()
            .ToList();

    /// <summary>
    /// Builds a <see cref="ProjectFile"/> from a full MSBuild <see cref="ProjectEvaluation"/>
    /// (the PRIMARY load path — <see cref="MSBuildEvaluator"/>), so every value comes from the
    /// SDK's own evaluation (conditions, imports, and <c>$(...)</c> expansions all resolved)
    /// rather than the shallow <see cref="XDocument"/> approximation of <see cref="Parse"/>.
    /// Each evaluated field maps onto the existing shape so nothing downstream in
    /// <see cref="ProjectLoader"/> changes: the per-TFM <see cref="TfmEvaluation.DefineConstants"/>
    /// become one <see cref="ConditionalDefineConstants"/> group per TFM (so
    /// <see cref="DefineConstantsFor"/> resolves the right per-framework symbols — #245/#246),
    /// the union of the per-TFM <see cref="TfmEvaluation.Compile"/> sets becomes
    /// <see cref="CompileFiles"/>, each TFM's evaluated <c>LangVersion</c> becomes its
    /// <see cref="LangVersions"/> entry (the SDK fills in the framework's default when the project
    /// sets none, so every TFM has one), and the project-level scalars
    /// (<see cref="NullableContextOptions"/>, <see cref="ImplicitUsingsEnabled"/>) are taken from
    /// the project's NEWEST RESOLVABLE TFM (the #240 ordering), which is the TFM
    /// <see cref="ProjectLoader"/> binds every file against.
    /// </summary>
    /// <remarks>
    /// <paramref name="internalsVisibleToAssemblies"/> is sourced from the shallow
    /// <see cref="Parse"/> (carried over by the loader), because the
    /// <c>&lt;InternalsVisibleTo&gt;</c> ItemGroup is not among the items
    /// <see cref="MSBuildEvaluator"/> requests — it is orthogonal to property/Compile
    /// evaluation, so the existing shallow read still supplies it (preserving the IVT-synthesis
    /// feature). Every other field comes from evaluation.
    /// </remarks>
    public static ProjectFile FromEvaluation(
        IReadOnlyList<string> internalsVisibleToAssemblies,
        ProjectEvaluation projectEvaluation)
    {
        var targetFrameworks
            = projectEvaluation
                .TargetFrameworks
                .Select(moniker => new TargetFramework(moniker))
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
            // Every evaluated DefineConstants set is per-TFM (above), so there is no
            // TFM-agnostic unconditional set to carry — DefineConstantsFor unions the
            // per-TFM group with the framework symbols PreprocessorSymbols injects.
            DefineConstants: [],
            ImplicitUsingsEnabled: tfmEvaluation.ImplicitUsings,
            InternalsVisibleToAssemblies: internalsVisibleToAssemblies,
            LangVersions: projectEvaluation
                .TfmEvaluations
                .Where(entry => entry.Value.LangVersion is not null)
                .ToDictionary(
                    entry => new TargetFramework(entry.Key),
                    entry => entry.Value.LangVersion!),
            NullableContextOptions: ParseNullableContext(
                tfmEvaluation.Nullable),
            ProjectFilePath: projectEvaluation.ProjectFilePath,
            ProjectReferences: EvaluatedProjectReferences(
                projectEvaluation),
            TargetFrameworks: targetFrameworks)
        {
            AssemblyName = tfmEvaluation.AssemblyName,
        };
    }

    // The evaluation of the project's NEWEST RESOLVABLE TFM — the highest net{N}.{M}, else
    // the first TFM — mirroring the #240 ordering ProjectLoader binds every file against. The
    // project-level scalars (Nullable, ImplicitUsings) are read from it, so csf
    // sees the same values the picked-[0] compilation does. A project always has at least one
    // TFM (MSBuildEvaluator fails otherwise), so the evaluation lookup never misses.
    private static TfmEvaluation NewestResolvableEvaluation(
        ProjectEvaluation projectEvaluation,
        IReadOnlyList<TargetFramework> targetFrameworks)
    {
        var primaryTargetFramework
            = targetFrameworks
                .OrderBy(
                    NotResolvableRank)
                .ThenByDescending(
                    targetFramework =>
                        targetFramework
                            .NetVersion
                        ?? new Version(
                            0,
                            0))
                .ThenBy(
                    targetFramework => targetFramework.Moniker,
                    StringComparer.Ordinal)
                .First();

        return projectEvaluation
            .TfmEvaluations[primaryTargetFramework.Moniker];
    }

    // 0 for a resolvable net{N}.{M} TFM (a real ref pack), 1 otherwise — the same primary
    // ascending key ProjectLoader.NotResolvableTfmRank uses so a resolvable TFM is preferred
    // for the project-level scalars (#240).
    private static int NotResolvableRank(
        TargetFramework targetFramework)
        => targetFramework
            .NetVersion is null
            ? 1
            : 0;

    // The union of every TFM's evaluated Compile set, as absolute paths. ProjectFile's
    // CompileFiles is TFM-agnostic (the loader compiles every file under every TFM), so the
    // union is the faithful projection — a file compiled under any TFM belongs to the
    // project's source universe. Deterministically ordered.
    private static List<string> EvaluatedCompileFiles(
        ProjectEvaluation projectEvaluation)
        => projectEvaluation
            .TfmEvaluations
            .Values
            .SelectMany(tfmEvaluation => tfmEvaluation.Compile)
            .Distinct(
                StringComparer.Ordinal)
            .OrderBy(
                file => file,
                StringComparer.Ordinal)
            .ToList();

    // One ConditionalDefineConstants group per TFM, carrying that TFM's fully-evaluated
    // symbols. DefineConstantsFor(tfm) then selects exactly the matching group, so each
    // (project, TFM) compilation parses with its own per-framework symbols (#245/#246) —
    // unioned with the framework symbols PreprocessorSymbols.AddFrameworkSymbols injects (a
    // project's evaluated DefineConstants can OMIT e.g. NET8_0, so the framework symbols
    // still come from the TFM, not from here).
    private static List<ConditionalDefineConstants> EvaluatedConditionalDefineConstants(
        ProjectEvaluation projectEvaluation)
        => projectEvaluation
            .TfmEvaluations
            .Select(
                pair =>
                    new ConditionalDefineConstants(
                        SplitList(
                            pair
                                .Value
                                .DefineConstants)
                            .Distinct()
                            .ToList(),
                        new TargetFramework(
                            pair.Key)))
            .ToList();

    // The union of every TFM's evaluated ProjectReferences (path + PrivateAssets +
    // ReferenceOutputAssembly), deduped by path. The loader walks ProjectReferences
    // TFM-agnostically (TransitiveProjectReferences / InSetDependencyEdges), so the union is the
    // projection it needs; first occurrence of a path wins (the metadata is identical across TFMs
    // for a given edge in practice).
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
            if (seenPaths.Add(projectReferenceEntry.Path))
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
                langVersion.Trim(),
                out var specified))
        {
            return specified
                .MapSpecifiedToEffectiveVersion();
        }

        // A version newer than this Roslyn knows, from a newer SDK, reads at the newest it has,
        // as a framework newer than it does; any other value it cannot read, at the framework's
        // default.
        var newest
            = LanguageVersion
                .Latest
                .MapSpecifiedToEffectiveVersion();

        return LangVersionMajor(langVersion) > MajorOf(newest)
            ? newest
            : SdkDefaultLanguageVersion(
                targetFramework);
    }

    // SdkDefaultCSharpMajor as a language version: 7 is C# 7.3, and a framework newer than this
    // Roslyn knows compiles at the newest version it has (the SDK caps net12.0 at 15 too).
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

    // The C# major the SDK compiles a target framework at when the project sets no LangVersion,
    // as the SDK's own evaluation reports it: net6.0 → 10 … net11.0 → 15 (major + 4); net5.0 → 9;
    // netstandard2.1 and netcoreapp3.x → 8; netstandard2.0 and older, netcoreapp2.x, net4x and
    // anything unrecognised → 7 (C# 7.3).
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

    // A <LangVersion> value's major: numeric forms (10, 10.0, 7.3) truncate to their integer
    // part; latest / latestMajor / preview / default are unbounded (default is the newest major
    // the compiler supports, not the framework's default: a netstandard2.0 project with
    // <LangVersion>default</LangVersion> compiles a file-scoped namespace); anything else → 0
    // (conservative).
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

        // Kept for the run only (RunScope): the next run a daemon serves reads the project as
        // it is then.
        return RunScope.Active is { } runScope
            ? runScope
                .ParsedProjects
                .GetOrAdd(
                    fullProjectPath,
                    static path => ParseUncached(path))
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
            // The .csproj inherits TargetFramework from an ancestor
            // Directory.Build.props (MSBuild's implicit-import rule). Walk up
            // looking for the first one that declares one. Without this csf
            // would silently skip every project whose TFM lives in a parent
            // .props file (the typical layout in csf's own self-load case).
            targetFrameworks
                = InheritedTargetFrameworks(
                    projectDirectory);
        }

        // A LangVersion set in an ancestor Directory.Build.props is the project's own too: MSBuild
        // imports that file into every project below it.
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

    // Walks up from <paramref name="projectDirectory"/> reading the first
    // Directory.Build.props that declares one or more TargetFramework(s). MSBuild
    // imports the first Directory.Build.props it finds; csf adopts the same rule.
    // Returns an empty list when no ancestor declares any.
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

    // The target framework monikers a `<TargetFramework>` / `<TargetFrameworks>` element
    // names. `$(...)`-valued tokens are dropped: csf's shallow parse ignores Conditions, so
    // a project that selects its TFM set with two condition-guarded elements (e.g.
    // `Condition="'$(LibraryFrameworks)'==''"` for the real list and the complementary
    // `Condition="'$(LibraryFrameworks)'!=''"` carrying the literal `$(LibraryFrameworks)`)
    // would otherwise yield a PHANTOM `$(LibraryFrameworks)` TargetFramework the real build
    // never produces — and because `$` sorts before every letter, that phantom compilation
    // becomes Compilations[0], the one SemanticModelProvider binds every file against, with
    // no DefineConstants (its `#if` polyfills flip on) and a semantic model that diverges
    // from every real TFM (#237). This mirrors DefineConstantValues, which already drops
    // `$(...)` MSBuild references rather than treating them as literal symbols.
    private static List<TargetFramework> TargetFrameworkValues(
        XDocument xDocument)
    {
        return TargetFrameworkElements(
            xDocument)
            .SelectMany(element => SplitList(element.Value))
            .Where(moniker => !IsPropertyReference(moniker))
            .Select(moniker => new TargetFramework(moniker))
            .Distinct()
            .ToList();
    }

    // Every TargetFramework and TargetFrameworks element of the document, in that order.
    private static IEnumerable<XElement> TargetFrameworkElements(
        XDocument xDocument)
        => ElementsNamed(
            MsBuildProperty.TargetFramework,
            xDocument)
            .Concat(
                ElementsNamed(
                    MsBuildProperty.TargetFrameworks,
                    xDocument));

    // Walks up from <paramref name="projectDirectory"/> to the first Directory.Build.props that
    // declares a LangVersion, as InheritedTargetFrameworks does for target frameworks. Null when
    // no ancestor declares one.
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

    // The last <LangVersion> element value, or null when none is declared.
    // "Last" mirrors MSBuild's last-write-wins property semantics.
    private static string? LangVersionValue(
        XDocument xDocument)
        => ElementsNamed(
            MsBuildProperty.LangVersion,
            xDocument)
            .Select(
                element =>
                    element
                        .Value
                        .Trim())
            .Where(value => value.Length > 0)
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

    // `<Compile Remove="..." />` may name one file OR a glob (`Cases\**\*.cs` — the
    // shape a test project uses to exclude fixture sources). A glob was previously
    // treated as one literal path that matched nothing, so the excluded files stayed in
    // the compilation and the reorder pre-pass tried to rewrite them. Expand a glob and
    // drop every matching file.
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
                regex.IsMatch);
    }

    private static bool ContainsGlob(
        string pattern)
        => pattern
            .Contains(
                '*')
            || pattern
                .Contains(
                    '?');

    // Translates an MSBuild file glob (already rooted to an absolute path) into an
    // anchored regex: `**` spans directories, `*` matches within a path segment, `?`
    // matches one non-separator character; every other character is literal.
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
                                character.ToString()));
            }
        }

        stringBuilder
            .Append(
                '$');

        return new Regex(
            stringBuilder.ToString());
    }

    // One ConditionalDefineConstants per DefineConstants element whose enclosing
    // PropertyGroup (or own element) carries a `'$(TargetFramework)' == 'xxx'`
    // condition.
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
                            element.Value)
                            .Where(constant => !IsPropertyReference(constant))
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
            MsBuildProperty.DefineConstants,
            xDocument)
            .Where(element => ConditionTargetFramework(element) is null)
            .SelectMany(element => SplitList(element.Value))
            .Where(constant => !IsPropertyReference(constant))
            .Distinct()
            .ToList();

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

            if (match.Success)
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

    // ElementsNamed overload that descends from a single XElement (for nested element
    // lookups). The XDocument overload above descends from the document root; both
    // share the LocalName-only match.
    // A `$(Name)` MSBuild reference where a literal was expected (`$(TargetFramework)` in a
    // list of monikers, `$(DefineConstants)` in a list of symbols): not a value to read.
    private static bool IsPropertyReference(
        string token)
        => token
            .StartsWith(
                '$');

    // `<ImplicitUsings>` is enable | disable | true | false (MSBuild compares it
    // case-insensitively); last-wins mirrors MSBuild property semantics. When on,
    // the SDK adds a fixed `global using` set to every file's scope, which csf
    // must replicate or files relying on it fail to bind.
    private static bool ImplicitUsingsEnabledValue(
        XDocument xDocument)
    {
        var value
            = ElementsNamed(
                "ImplicitUsings",
                xDocument)
                .Select(
                    element =>
                        element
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

    // The assembly names a project grants internals access to via
    // `<InternalsVisibleTo Include="X" />` ItemGroup items. The SDK turns each such
    // MSBuild item into an `[assembly: InternalsVisibleTo("X")]` attribute it writes
    // to a GENERATED obj/<config>/<tfm>/<AssemblyName>.AssemblyAttributes.cs file at
    // build time — a file csf never compiles (it builds compilations from SOURCE and
    // excludes obj/). Reading the grant names here lets ProjectLoader synthesize that
    // attribute back into the compilation, exactly as it synthesizes <ImplicitUsings>
    // global usings from another generated obj/ file it cannot see. Without it a
    // CompilationReference to the granting project grants internals to nobody and a
    // legitimately-IVT-visible internal type reports CS0122 "inaccessible" in the
    // consuming (e.g. test) project, misfiring the semantic rules.
    //
    // v1 scope is the `<InternalsVisibleTo>` ITEM form declared in THIS project file
    // only. The `[assembly: InternalsVisibleTo]` source-attribute form, the
    // `<AssemblyAttribute>` MSBuild-item form, and Directory.Build.props inheritance
    // are out of scope: each degrades safely (the grant is simply not synthesized, so
    // the affected internal stays inaccessible — the conservative pre-fix behaviour).
    private static List<string> InternalsVisibleToValues(
        XDocument xDocument)
        => ElementsNamed(
            "InternalsVisibleTo",
            xDocument)
            .Select(
                IncludeOf)
            .Where(
                include =>
                    !string
                        .IsNullOrEmpty(
                            include))
            .Select(include => include!.Trim())
            .Distinct()
            .OrderBy(
                assemblyName => assemblyName,
                StringComparer.Ordinal)
            .ToList();

    // `<Nullable>` is enable | disable | annotations | warnings (MSBuild compares it
    // case-insensitively); last-wins mirrors MSBuild property semantics. An absent
    // element leaves the project nullable-oblivious — the SDK default for a project
    // that does not opt in. The result becomes the compilation's
    // NullableContextOptions so the SemanticModel reports real reference-type
    // annotations (a nullable-aware model is what the semantic cleanup rewriters read).
    private static NullableContextOptions NullableContextOptionsValue(
        XDocument xDocument)
        => ParseNullableContext(
            ElementsNamed(
                "Nullable",
                xDocument)
                .Select(
                    element =>
                        element
                            .Value
                            .Trim())
                .LastOrDefault());

    // Maps the `<Nullable>` string to its NullableContextOptions value: enable →
    // Enable, disable → Disable, annotations → Annotations, warnings → Warnings.
    // null / empty / unknown → Disable, keeping the formatter conservative (it never
    // assumes a nullable context the project did not declare).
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

        foreach (var element in ElementsNamed("ProjectReference", xDocument))
        {
            var include
                = IncludeOf(
                    element);

            if (string.IsNullOrEmpty(include))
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

    // An item's Include attribute, null when the item has none.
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

    // PrivateAssets="All" (case-insensitive) on a ProjectReference means: consumers of
    // THIS project don't see the reference's transitive closure. MSBuild allows the
    // value as either an XML attribute or a nested element; both are accepted, child
    // element wins if both are present (matches MSBuild precedence).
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

    // ReferenceOutputAssembly="false" marks an analyzer / build-only ProjectReference whose output
    // assembly is NOT a compile reference (see ProjectReferenceEntry). Like PrivateAssets, MSBuild
    // accepts it as an XML attribute or a nested element; child element wins if both are present.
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

    // An item's metadata as MSBuild reads it from a project file: a nested element or an
    // attribute of the item, the element winning when both are present.
    private static string? ChildOrAttributeValue(
        XElement item,
        string name)
        => ElementsNamed(
            name,
            item)
            .Select(element => element.Value)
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
                element =>
                    element.Name.LocalName == localName);
    }

    // A literal `<AssemblyName>` (last wins, as MSBuild's); one built from a property stays
    // unknown. A project that sets `<PackageId>` and no `<AssemblyName>` keeps the SDK's
    // default, the file name, while the restore graph names it after the package: the
    // loader's assets fallback would name the compilation after the package and an
    // [InternalsVisibleTo] grant would miss it (audit PKG, 2026-12-13).
    private static string? AssemblyNameValue(
        string fullProjectPath,
        XDocument xDocument)
    {
        var literal
            = ElementsNamed(
                "AssemblyName",
                xDocument)
                .Select(
                    element =>
                        element
                            .Value
                            .Trim())
                .LastOrDefault(value => value.Length > 0);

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
                element =>
                    element.Name.LocalName == localName);
    }

    // One target framework's C# major: its LangVersion's when csf knows it, else the SDK default.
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
