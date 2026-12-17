using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace Csf.Workspace.Loading;

/// <summary>
/// Evaluates a project the way the SDK does — by shelling out to
/// <c>dotnet msbuild &lt;proj&gt; -getProperty/-getItem</c> — and maps the JSON it prints
/// to a <see cref="ProjectEvaluation"/>. Running <c>dotnet</c> as a subprocess is AOT-safe
/// (the same pattern as <see cref="RestoreInvoker"/>): it does NOT host MSBuild in-process
/// via reflection. The JSON is parsed through a source-generated
/// <see cref="MSBuildEvaluationJsonContext"/>, so there is no reflection-based
/// deserialization either — the whole component is NativeAOT-clean.
/// </summary>
/// <remarks>
/// <para>
/// THE CLI OUTPUT SHAPE (measured against the SDK, step 0 of #151 slice 1):
/// </para>
/// <para>
/// Requesting two or more <c>-getProperty</c>, OR any <c>-getItem</c>, prints a JSON object
/// — a SINGLE <c>-getProperty</c> with no <c>-getItem</c> prints a bare string instead, so
/// every call here requests at least two values (the outer call) or an item (the per-TFM
/// call) to force the object shape:
/// </para>
/// <code>
/// {
///   "Properties": { "TargetFrameworks": "net9.0;netstandard2.0", "TargetFramework": "" },
///   "Items": {
///     "Compile":          [ { "Identity": "Program.cs", "FullPath": "/abs/Program.cs", ... } ],
///     "ProjectReference": [ { "Identity": "../lib/Lib.csproj", "FullPath": "/abs/Lib.csproj",
///                             "PrivateAssets": "All", ... } ]
///   }
/// }
/// </code>
/// <para>
/// THE FIRST CALL asks for everything at once: the TFM properties and the per-framework
/// properties and items. <c>TargetFrameworks</c> is the evaluated semicolon-list for a
/// multi-TFM project (with the #237 <c>$(LibraryFrameworks)</c> phantom GONE — the condition
/// is evaluated), and is empty for a single-TFM project, where <c>TargetFramework</c> carries
/// the single moniker instead. For a single-TFM project this one evaluation IS the project's
/// evaluation — it is what <c>dotnet build</c> evaluates, no global property added — so the
/// result is used as it stands and the project costs one <c>dotnet msbuild</c> process, not
/// two. (On the 7,506-file reference corpus the evaluation processes were the loader's whole
/// cost: 234 CPU-s over 89 compilations, about 1.7 s each.)
/// </para>
/// <para>
/// THE PER-TFM CALL, made only for a multi-TFM project, requires <c>-p:TargetFramework=T</c>:
/// WITHOUT it a multi-TFM project returns an empty <c>Compile</c> set and an empty
/// <c>TargetFramework</c>, and the <c>DefineConstants</c> are not the per-framework symbols.
/// WITH it, each TFM yields its own fully-evaluated <c>DefineConstants</c> (net8.0 →
/// <c>...;NET8_0;NETCOREAPP</c>; netstandard2.0 → <c>...;NETSTANDARD2_0</c>; they DIFFER — the
/// #245/#246 capability) and its own <c>Compile</c> set. The first call's items and
/// per-framework properties are those of the outer build and are not used.
/// </para>
/// <para>
/// FAILURE: a <c>global.json</c> pinning an absent SDK exits non-zero (155) and prints the
/// installed-SDK list (NOT JSON) to stdout — caught both by the non-zero exit guard and by
/// the JSON-parse guard. A non-zero exit / unparseable output / timeout / empty TFM list all
/// map to <see cref="EvaluationResult.Failure"/>; this method never throws to the caller (the
/// loader degrades to the shallow <see cref="ProjectFile"/> parser — §3 of the design).
/// </para>
/// </remarks>
public static class MSBuildEvaluator
{
    // The target the batch injects into every project's Microsoft.Common.targets, through the
    // ImportAfter wildcard under MSBuildUserExtensionsPath. It writes the project's evaluation as
    // lines; the values go through MSBuild's own escaping so a `;` in a property value or a path
    // stays one value, and a tab (%09) separates the fields. Each line's first field is its tag
    // and its field count is fixed per tag: Row names both for the reader, BatchRow.Read.
    private const string EvaluateTargets
        = """
        <Project>
          <Target Name="CsfEvaluateInner">
            <PropertyGroup>
              <_CsfOut>$(CsfResultsDirectory)/$([System.Guid]::NewGuid().ToString("N")).tsv</_CsfOut>
            </PropertyGroup>
            <ItemGroup>
              <_CsfLine Include="project%09$([MSBuild]::Escape($(MSBuildProjectFullPath)))" />
              <_CsfLine Include="prop%09TargetFramework%09$([MSBuild]::Escape($(TargetFramework)))" />
              <_CsfLine Include="prop%09TargetFrameworks%09$([MSBuild]::Escape($(TargetFrameworks)))" />
              <_CsfLine Include="prop%09AssemblyName%09$([MSBuild]::Escape($(AssemblyName)))" />
              <_CsfLine Include="prop%09DefineConstants%09$([MSBuild]::Escape($(DefineConstants)))" />
              <_CsfLine Include="prop%09ImplicitUsings%09$([MSBuild]::Escape($(ImplicitUsings)))" />
              <_CsfLine Include="prop%09LangVersion%09$([MSBuild]::Escape($(LangVersion)))" />
              <_CsfLine Include="prop%09Nullable%09$([MSBuild]::Escape($(Nullable)))" />
              <_CsfLine Include="prop%09OutputType%09$([MSBuild]::Escape($(OutputType)))" />
              <_CsfLine Include="prop%09RootNamespace%09$([MSBuild]::Escape($(RootNamespace)))" />
              <_CsfLine Include="@(Compile->'compile%09%(FullPath)')" />
              <_CsfLine Include="@(ProjectReference->'projref%09%(FullPath)%09%(PrivateAssets)%09%(ReferenceOutputAssembly)')" />
            </ItemGroup>
            <WriteLinesToFile File="$(_CsfOut)" Lines="@(_CsfLine)" Overwrite="true" />
          </Target>
        </Project>
        """;

    private const int EvaluationsPerBatchNode
        = 8;

    // The batch (EvaluateAll): one `dotnet msbuild` process evaluates every project of a
    // global.json group. Its node count stays small on purpose: evaluating a project whose SDK
    // imports are already loaded takes tens of milliseconds, and every extra node is a runtime
    // start-up that loads them again (40 projects: 4 nodes 0.7 s / 2.3 CPU-s, 16 nodes
    // 1.0 s / 7.8 CPU-s, 40 processes 1.9 s / 17 CPU-s).
    private const int MaxBatchNodes
        = 4;

    // How many trailing characters of MSBuild's stderr to fold into a non-zero-exit failure
    // reason. MSBuild prints the actionable error (e.g. an unresolved import / SDK) at the END
    // of stderr, so the TAIL is the diagnostic part; capping it keeps the FailureReason bounded.
    private const int StandardErrorTailLength
        = 500;

    // A single MSBuild evaluation is fast (~0.6s cold per project×TFM), but a pathological
    // import graph or a hung restore must not wedge the caller. Bound every subprocess.
    private static readonly TimeSpan EvaluationTimeout
        = TimeSpan
            .FromSeconds(
                60);

    // What a framework's evaluation must answer: the items and properties the model is built from.
    private static readonly string[] PerFrameworkItems =
    [
        "Compile",
        "ProjectReference",
    ];

    private static readonly string[] PerFrameworkProperties =
    [
        "AssemblyName",
        MsBuildProperty.DefineConstants,
        "ImplicitUsings",
        MsBuildProperty.LangVersion,
        "Nullable",
        "OutputType",
        "RootNamespace",
    ];

    private static readonly TimeSpan BatchTimeoutBase
        = TimeSpan
            .FromSeconds(
                60);

    private static readonly TimeSpan BatchTimeoutPerEvaluation
        = TimeSpan
            .FromSeconds(
                2);

    private static readonly TimeSpan BatchTimeoutCap
        = TimeSpan
            .FromMinutes(
                10);

    private static int _batchedEvaluationCount;

    private static int _processCount;

    /// <summary>
    /// How many evaluations <see cref="EvaluateAll"/> has delivered in this run
    /// (<see cref="RunScope"/>), or in this process outside a run.
    /// </summary>
    public static int BatchedEvaluationCount
        => Volatile
            .Read(
                ref _batchedEvaluationCount);

    /// <summary>
    /// How many <c>dotnet msbuild</c> processes this run (<see cref="RunScope"/>) has started for
    /// evaluation, or this process outside a run: one per single-TFM project, one plus one per
    /// framework for a multi-TFM project. The <c>CSF_PHASE_TIMINGS=1</c> loader detail line
    /// reports it.
    /// </summary>
    public static int ProcessCount
        => Volatile
            .Read(
                ref _processCount);

    /// <summary>
    /// Starts both counts from zero, for the run that begins: a daemon serves many runs from one
    /// process, and each run's loader detail line reports that run's processes and evaluations.
    /// </summary>
    internal static void BeginRun()
    {
        Volatile
            .Write(
                ref _processCount,
                0);

        Volatile
            .Write(
                ref _batchedEvaluationCount,
                0);
    }

    /// <summary>
    /// Fully evaluates <paramref name="projectPath"/> via <c>dotnet msbuild</c>. Returns
    /// <see cref="EvaluationResult.Success"/> with the <see cref="ProjectEvaluation"/> when
    /// every call parsed, else <see cref="EvaluationResult.Failure"/> with a human-readable
    /// reason. Never throws for an evaluation failure.
    /// </summary>
    public static EvaluationResult Evaluate(
        string projectPath)
    {
        var timestamp
            = WorkspacePhaseTimers.Now();

        try
        {
            var fullProjectPath
                = Path
                    .GetFullPath(
                        projectPath);

            var firstCall
                = ResolveTargetFrameworks(
                    fullProjectPath);

            if (firstCall
                    .Reason is { } reason)
            {
                return EvaluationResult
                    .Failure(
                        reason,
                        processesStarted: 1);
            }

            // A single-TFM project is evaluated by its first call, the way `dotnet build`
            // evaluates it: no second process.
            if (firstCall.TargetFrameworks.Count == 1
                && string
                    .IsNullOrEmpty(
                        PropertyOrNull(
                            MsBuildProperty.TargetFrameworks,
                            firstCall
                                .Result!
                                .Properties
                                ?? new Dictionary<string, string>(
                                    StringComparer.Ordinal))))
            {
                return EvaluationResult
                    .Success(
                        new ProjectEvaluation(
                            ProjectFilePath: fullProjectPath,
                            TargetFrameworks: firstCall.TargetFrameworks,
                            TfmEvaluations: new Dictionary<string, TfmEvaluation>(
                                StringComparer.Ordinal)
                            {
                                [firstCall.TargetFrameworks[0]]
                                    = ToTfmEvaluation(
                                        firstCall.Result),
                            }),
                        processesStarted: 1);
            }

            return EvaluateEachTargetFramework(
                fullProjectPath: fullProjectPath,
                processesStarted: 1,
                targetFrameworks: firstCall.TargetFrameworks);
        }
        finally
        {
            WorkspacePhaseTimers
                .Add(
                    WorkspacePhase.MsBuildEval,
                    timestamp);
        }
    }

    // The first call: resolve the TFM list, and carry the per-framework properties and items
    // so a single-TFM project needs no second call. A multi-TFM project names its frameworks
    // in `TargetFrameworks` (semicolon-list); a single-TFM project leaves that empty and
    // names the one moniker in `TargetFramework`. Either yields a non-empty list, or this
    // is a failure (a project with no resolvable TFM is not something csf can model).
    private static (string? Reason, IReadOnlyList<string> TargetFrameworks, MSBuildResult? Result) ResolveTargetFrameworks(
        string fullProjectPath)
    {
        var msBuildOutput
            = RunMSBuild(
                fullProjectPath: fullProjectPath,
                items: PerFrameworkItems,
                properties: [
                    MsBuildProperty.TargetFrameworks,
                    MsBuildProperty.TargetFramework,
                    ..PerFrameworkProperties
                ],
                targetFramework: null);

        if (msBuildOutput
                .Reason is { } reason)
        {
            return (
                reason,
                [],
                null);
        }

        var msBuildResult
            = ParseMSBuildResult(
                msBuildOutput
                    .StandardOutput!);

        if (msBuildResult is null)
        {
            return (
                "MSBuild produced unparseable output for the TFM resolution call.",
                [],
                null);
        }

        var targetFrameworks
            = TargetFrameworkList(
                msBuildResult);

        if (targetFrameworks.Count == 0)
        {
            return (
                "MSBuild resolved no target frameworks for the project.",
                [],
                null);
        }

        return (
            null,
            targetFrameworks,
            msBuildResult);
    }

    // The resolved TFM list: the semicolon-split `TargetFrameworks` for a multi-TFM
    // project, else the single `TargetFramework`. MSBuild has already evaluated the
    // conditions, so no `$(...)` phantom survives — but a defensive split-and-filter on
    // empties keeps an unexpected shape from yielding a blank moniker.
    private static List<string> TargetFrameworkList(
        MSBuildResult msBuildResult)
    {
        var properties
            = msBuildResult
                .Properties;

        if (properties is null)
        {
            return [];
        }

        var targetFrameworks
            = PropertyOrNull(
                MsBuildProperty.TargetFrameworks,
                properties);

        if (targetFrameworks is not null)
        {
            return SplitList(
                targetFrameworks);
        }

        var targetFramework
            = PropertyOrNull(
                MsBuildProperty.TargetFramework,
                properties);

        return targetFramework is null
            ? []
            : [
                targetFramework
            ];
    }

    // The per-TFM loop: one MSBuild call per TFM (the `-p:TargetFramework=T` is mandatory —
    // see the class remarks). Any single TFM failing fails the whole evaluation, so the
    // caller never sees a half-populated model.
    private static EvaluationResult EvaluateEachTargetFramework(
        string fullProjectPath,
        int processesStarted,
        IReadOnlyList<string> targetFrameworks)
    {
        Dictionary<string, TfmEvaluation> tfmEvaluations
            = new(
                StringComparer.Ordinal);

        foreach (string targetFramework in targetFrameworks)
        {
            var tfmEvaluationResult
                = EvaluateTargetFramework(
                    fullProjectPath,
                    targetFramework);

            processesStarted++;

            if (tfmEvaluationResult
                    .Reason is { } reason)
            {
                return EvaluationResult
                    .Failure(
                        reason,
                        processesStarted);
            }

            tfmEvaluations
                .Add(
                    targetFramework,
                    tfmEvaluationResult
                        .Evaluation!);
        }

        return EvaluationResult
            .Success(
                new ProjectEvaluation(
                    ProjectFilePath: fullProjectPath,
                    TargetFrameworks: targetFrameworks,
                    TfmEvaluations: tfmEvaluations),
                processesStarted);
    }

    private static (string? Reason, TfmEvaluation? Evaluation) EvaluateTargetFramework(
        string fullProjectPath,
        string targetFramework)
    {
        var msBuildOutput
            = RunMSBuild(
                fullProjectPath: fullProjectPath,
                items: PerFrameworkItems,
                properties: PerFrameworkProperties,
                targetFramework: targetFramework);

        if (msBuildOutput
                .Reason is { } reason)
        {
            return (
                reason,
                null);
        }

        var msBuildResult
            = ParseMSBuildResult(
                msBuildOutput
                    .StandardOutput!);

        if (msBuildResult is null)
        {
            return (
                $"MSBuild produced unparseable output for target framework '{targetFramework}'.",
                null);
        }

        return (
            null,
            ToTfmEvaluation(
                msBuildResult));
    }

    // Mirrors RestoreInvoker.Restore: a bounded `dotnet` subprocess with both pipes drained
    // concurrently (a full OS pipe buffer otherwise deadlocks WaitForExit). Returns the
    // stdout on a clean exit, else a failure reason — `dotnet` not on PATH, a non-zero exit,
    // or a timeout (the process is killed). Never throws.
    private static (string? Reason, string? StandardOutput) RunMSBuild(
        string fullProjectPath,
        IReadOnlyList<string> items,
        IReadOnlyList<string> properties,
        string? targetFramework)
    {
        var processStartInfo
            = MSBuildStartInfo(
                fullProjectPath,
                items,
                properties,
                targetFramework);

        Interlocked
            .Increment(
                ref _processCount);

        try
        {
            return RunToCompletion(
                processStartInfo,
                EvaluationTimeout);
        }
        catch (Exception exception)
        when (exception is System.ComponentModel.Win32Exception
            or InvalidOperationException)
        {
            // `dotnet` is neither on PATH nor in any dotnet root, or the process could not be
            // started.
            return (
                $"Could not start '{DotnetInstallation.Executable}' for MSBuild evaluation (set DOTNET_ROOT, or put dotnet on PATH).",
                null);
        }
    }

    private static ProcessStartInfo MSBuildStartInfo(
        string fullProjectPath,
        IReadOnlyList<string> items,
        IReadOnlyList<string> properties,
        string? targetFramework)
    {
        ProcessStartInfo processStartInfo
            = new(
                DotnetInstallation.Executable)
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                // `dotnet` resolves `global.json` (the SDK pin) from the WORKING directory,
                // not from the target project's directory — so the evaluation must run with
                // the project's own directory as CWD to honor the project's governing
                // global.json, exactly as a `dotnet build` in that directory would. Without
                // this, a project pinned to an absent SDK would still evaluate (against the
                // ambient SDK), diverging from the real build (§3 of the design).
                WorkingDirectory
                    = Path
                        .GetDirectoryName(
                            fullProjectPath),
            };

        // An evaluation starts no worker node, but it is the same child csf reads to the end
        // as the restore (see RestoreInvoker.WithoutReusedNodes).
        RestoreInvoker
            .WithoutReusedNodes(
                processStartInfo);

        processStartInfo
            .ArgumentList
            .Add(
                "msbuild");

        processStartInfo
            .ArgumentList
            .Add(
                fullProjectPath);

        if (targetFramework is not null)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    $"-p:TargetFramework={targetFramework}");
        }

        foreach (string property in properties)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    $"-getProperty:{property}");
        }

        foreach (string item in items)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    $"-getItem:{item}");
        }

        return processStartInfo;
    }

    private static MSBuildResult? ParseMSBuildResult(
        string standardOutput)
    {
        try
        {
            return JsonSerializer
                .Deserialize(
                    standardOutput,
                    MSBuildEvaluationJsonContext
                        .Default
                        .MSBuildResult);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Evaluates every project in <paramref name="projectPaths"/> with ONE <c>dotnet msbuild</c>
    /// process per <c>global.json</c> group instead of one per project (<see cref="Evaluate"/>).
    /// The process builds a generated traversal project whose MSBuild task runs, in every
    /// project, a target csf injects through the user-extensions import of
    /// <c>Microsoft.Common.targets</c>; the target writes the (project, framework) evaluation to
    /// a file, so a project that fails costs that project alone. The result holds the evaluations
    /// that succeeded, by full project path; a project absent from it is evaluated by
    /// <see cref="Evaluate"/> as before. The batch is a shortcut to the same answer, never a
    /// different one:
    /// <list type="bullet">
    /// <item>a single-framework project is evaluated with no global property, as <c>dotnet build</c>
    /// evaluates it and as <see cref="Evaluate"/>'s first call does;</item>
    /// <item>a project whose <c>&lt;TargetFrameworks&gt;</c> the shallow parse can read is evaluated
    /// once per declared framework with <c>TargetFramework=T</c>, as <see cref="Evaluate"/>'s
    /// per-framework calls do; the evaluation's own <c>TargetFrameworks</c> must name exactly
    /// the declared set, else the project is left to <see cref="Evaluate"/> (a conditional or
    /// re-assigned declaration);</item>
    /// <item>a project that cannot be evaluated (a bad import, a missing SDK), or that turns the
    /// user-extensions import off, writes no file and is left to <see cref="Evaluate"/>, which
    /// reports the failure as before;</item>
    /// <item>when the user has MSBuild user extensions of their own, nothing is batched: csf's
    /// stand-in directory would hide them.</item>
    /// </list>
    /// </summary>
    public static BatchEvaluation EvaluateAll(
        IReadOnlyList<string> projectPaths)
    {
        var timestamp
            = WorkspacePhaseTimers.Now();

        Dictionary<string, ProjectEvaluation> evaluations
            = new(
                StringComparer.Ordinal);

        var processesStarted
            = 0;

        try
        {
            if (UserExtensionsArePresent())
            {
                return new BatchEvaluation(
                    evaluations,
                    processesStarted);
            }

            var requests
                = projectPaths
                    .Select(
                        Path.GetFullPath)
                    .Distinct(
                        StringComparer.Ordinal)
                    .Select(
                        BatchRequest.For)
                    .ToList();

            foreach (var group in requests
                    .GroupBy(
                        request =>
                            request
                                .GlobalJsonDirectory
                            ?? string.Empty,
                        StringComparer.Ordinal))
            {
                var groupRequests
                    = group
                        .ToList();

                // `dotnet` resolves global.json from the working directory (see MSBuildStartInfo):
                // the group's own, or any directory with none above it.
                var workingDirectory
                    = group.Key.Length == 0
                        ? Path
                            .GetDirectoryName(
                                groupRequests[0].ProjectPath)!
                        : group
                            .Key;

                processesStarted++;

                foreach (var (projectPath, evaluation) in EvaluateGroup(
                        groupRequests,
                        workingDirectory))
                {
                    evaluations[projectPath]
                        = evaluation;
                }
            }

            Interlocked
                .Add(
                    ref _processCount,
                    processesStarted);

            Interlocked
                .Add(
                    ref _batchedEvaluationCount,
                    evaluations.Count);

            return new BatchEvaluation(
                evaluations,
                processesStarted);
        }
        finally
        {
            WorkspacePhaseTimers
                .Add(
                    WorkspacePhase.MsBuildEval,
                    timestamp);
        }
    }

    // MSBuild's user-extensions directory (LocalApplicationData/Microsoft/MSBuild, the default of
    // MSBuildUserExtensionsPath), or the user's own setting of that property through the
    // environment: csf stands its own directory in for it, which only changes nothing when the
    // user has no extensions there.
    private static bool UserExtensionsArePresent()
    {
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name
                && string
                    .Equals(
                        name,
                        "MSBuildUserExtensionsPath",
                        StringComparison.OrdinalIgnoreCase)
                && entry.Value is string value
                && value.Length > 0)
            {
                return true;
            }
        }

        var localApplicationData
            = Environment
                .GetFolderPath(
                    Environment
                        .SpecialFolder
                        .LocalApplicationData);

        if (string.IsNullOrEmpty(localApplicationData))
        {
            return false;
        }

        var directory
            = Path
                .Combine(
                    localApplicationData,
                    "Microsoft",
                    "MSBuild");

        try
        {
            return Directory
                .Exists(
                    directory)
                && Directory
                    .EnumerateFileSystemEntries(
                        directory)
                    .Any();
        }
        catch (Exception exception)
        when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static Dictionary<string, ProjectEvaluation> EvaluateGroup(
        IReadOnlyList<BatchRequest> requests,
        string workingDirectory)
    {
        var batchDirectory
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-eval-" + Guid.NewGuid().ToString("N"));

        try
        {
            var resultsDirectory
                = Path
                    .Combine(
                        batchDirectory,
                        "results");

            var userExtensionsDirectory
                = Path
                    .Combine(
                        batchDirectory,
                        "user-extensions");

            var importAfterDirectory
                = Path
                    .Combine(
                        userExtensionsDirectory,
                        "Current",
                        "Microsoft.Common.targets",
                        "ImportAfter");

            Directory
                .CreateDirectory(
                    resultsDirectory);

            Directory
                .CreateDirectory(
                    importAfterDirectory);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            importAfterDirectory,
                            "Csf.Evaluate.targets"),
                    EvaluateTargets);

            var traversalPath
                = Path
                    .Combine(
                        batchDirectory,
                        "csf-eval.proj");

            File
                .WriteAllText(
                    traversalPath,
                    TraversalProject(
                        requests));

            var evaluationCount
                = requests
                    .Sum(
                        request =>
                            request
                                .DeclaredTargetFrameworks
                                ?.Count
                            ?? 1);

            // The exit code says nothing the files do not: a project that failed wrote none.
            _
                = RunToCompletion(
                    BatchStartInfo(
                        traversalPath,
                        workingDirectory,
                        userExtensionsDirectory,
                        resultsDirectory,
                        BatchNodes(
                            evaluationCount)),
                    BatchTimeout(
                        evaluationCount));

            return ReadBatchResults(
                requests,
                resultsDirectory);
        }
        catch (Exception exception)
        when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or System.ComponentModel.Win32Exception
            or InvalidOperationException)
        {
            return new Dictionary<string, ProjectEvaluation>(
                StringComparer.Ordinal);
        }
        finally
        {
            try
            {
                Directory
                    .Delete(
                        batchDirectory,
                        recursive: true);
            }
            catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException)
            {
                // The temp directory stays behind; nothing of the run depends on it.
            }
        }
    }

    // The traversal project: one item per (project, framework) evaluation, the MSBuild task over
    // them all. ContinueOnError keeps one project's failure from ending the task; its outputs
    // are not used (MSBuild drops them all when any project fails), the result files are.
    private static string TraversalProject(
        IReadOnlyList<BatchRequest> requests)
    {
        XElement items
            = new(
                "ItemGroup");

        foreach (var request in requests)
        {
            if (request
                    .DeclaredTargetFrameworks is { } targetFrameworks)
            {
                foreach (var targetFramework in targetFrameworks)
                {
                    items
                        .Add(
                            new XElement(
                                "CsfEvaluation",
                                new XAttribute(
                                    "Include",
                                    MSBuildEscape(
                                        request.ProjectPath)),
                                new XElement(
                                    "AdditionalProperties",
                                    "TargetFramework="
                                        + MSBuildEscape(
                                            targetFramework))));
                }
            }
            else
            {
                items
                    .Add(
                        new XElement(
                            "CsfEvaluation",
                            new XAttribute(
                                "Include",
                                MSBuildEscape(
                                    request.ProjectPath))));
            }
        }

        XElement task
            = new(
                "MSBuild",
                new XAttribute(
                    "Projects",
                    "@(CsfEvaluation)"),
                new XAttribute(
                    "Targets",
                    "CsfEvaluateInner"),
                new XAttribute(
                    "BuildInParallel",
                    "true"),
                new XAttribute(
                    "ContinueOnError",
                    "true"));

        XDocument document
            = new(
                new XElement(
                    "Project",
                    items,
                    new XElement(
                        "Target",
                        new XAttribute(
                            "Name",
                            "CsfEvaluate"),
                        task)));

        return document
            .ToString();
    }

    private static (string? Reason, string? StandardOutput) RunToCompletion(
        ProcessStartInfo processStartInfo,
        TimeSpan timeout)
    {
        using var process
            = Process
                .Start(
                    processStartInfo);

        if (process is null)
        {
            return (
                "The 'dotnet' process could not be started for MSBuild evaluation.",
                null);
        }

        // Drain both streams concurrently before waiting, mirroring RestoreInvoker.
        var standardOutputTask
            = process
                .StandardOutput
                .ReadToEndAsync();

        var standardErrorTask
            = process
                .StandardError
                .ReadToEndAsync();

        if (!process
            .WaitForExit(
                (int)timeout
                    .TotalMilliseconds))
        {
            KillProcess(
                process);

            return (
                $"MSBuild evaluation timed out after {timeout
                    .TotalSeconds:0} seconds.",
                null);
        }

        // The streams have a hard end once the process has exited; the reads complete.
        var standardOutput
            = standardOutputTask
                .Result;

        var standardError
            = standardErrorTask
                .Result;

        if (process.ExitCode != 0)
        {
            return (
                FailureReasonForExitCode(
                    process.ExitCode,
                    standardError),
                null);
        }

        return (
            null,
            standardOutput);
    }

    private static void KillProcess(
        Process process)
    {
        try
        {
            process
                .Kill(
                    entireProcessTree: true);
        }
        catch (Exception exception)
        when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or NotSupportedException)
        {
            // The process exited between the timeout and the kill, or could not be killed.
        }
    }

    // The failure reason for a non-zero MSBuild exit, with a TRIMMED tail of stderr folded in so
    // the cause (an unresolved import, a missing SDK) is diagnosable rather than just an exit code.
    // Empty / whitespace-only stderr falls back to the bare exit-code message.
    private static string FailureReasonForExitCode(
        int exitCode,
        string standardError)
    {
        var standardErrorTail
            = TrimmedStandardErrorTail(
                standardError);

        if (standardErrorTail.Length == 0)
        {
            return $"MSBuild evaluation exited with code {exitCode}.";
        }

        return $"MSBuild evaluation exited with code {exitCode}: {standardErrorTail}";
    }

    // The last StandardErrorTailLength characters of stderr, trimmed, with a leading ellipsis when
    // the original was longer than the cap. MSBuild prints the actionable error at the END of
    // stderr, so the tail is the diagnostic part.
    private static string TrimmedStandardErrorTail(
        string standardError)
    {
        var trimmedStandardError
            = standardError
                .Trim();

        if (trimmedStandardError.Length <= StandardErrorTailLength)
        {
            return trimmedStandardError;
        }

        return string
            .Concat(
                "…",
                trimmedStandardError
                    .AsSpan(
                        trimmedStandardError.Length - StandardErrorTailLength));
    }

    private static ProcessStartInfo BatchStartInfo(
        string traversalPath,
        string workingDirectory,
        string userExtensionsDirectory,
        string resultsDirectory,
        int nodes)
    {
        ProcessStartInfo processStartInfo
            = new(
                "dotnet")
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = workingDirectory,
            };

        RestoreInvoker
            .WithoutReusedNodes(
                processStartInfo);

        processStartInfo
            .ArgumentList
            .Add(
                "msbuild");

        processStartInfo
            .ArgumentList
            .Add(
                traversalPath);

        processStartInfo
            .ArgumentList
            .Add(
                "-t:CsfEvaluate");

        processStartInfo
            .ArgumentList
            .Add(
                "-nologo");

        processStartInfo
            .ArgumentList
            .Add(
                "-v:q");

        processStartInfo
            .ArgumentList
            .Add(
                "-nodeReuse:false");

        processStartInfo
            .ArgumentList
            .Add(
                $"-m:{nodes}");

        processStartInfo
            .ArgumentList
            .Add(
                $"-p:MSBuildUserExtensionsPath={MSBuildEscape(userExtensionsDirectory)}");

        processStartInfo
            .ArgumentList
            .Add(
                $"-p:CsfResultsDirectory={MSBuildEscape(resultsDirectory)}");

        return processStartInfo;
    }

    // MSBuild's escaping for a value in an item Include or a command-line property: the
    // characters it would otherwise read as syntax.
    private static string MSBuildEscape(
        string value)
        => value
            .Replace(
                "%",
                "%25")
            .Replace(
                ";",
                "%3B")
            .Replace(
                "$",
                "%24")
            .Replace(
                "@",
                "%40")
            .Replace(
                "'",
                "%27")
            .Replace(
                "*",
                "%2A")
            .Replace(
                "?",
                "%3F");

    private static int BatchNodes(
        int evaluationCount)
        => Math
            .Clamp(
                evaluationCount / EvaluationsPerBatchNode,
                1,
                MaxBatchNodes);

    private static TimeSpan BatchTimeout(
        int evaluationCount)
    {
        var timeout
            = BatchTimeoutBase
                + evaluationCount * BatchTimeoutPerEvaluation;

        return timeout < BatchTimeoutCap
            ? timeout
            : BatchTimeoutCap;
    }

    private static Dictionary<string, ProjectEvaluation> ReadBatchResults(
        IReadOnlyList<BatchRequest> requests,
        string resultsDirectory)
    {
        Dictionary<string, List<BatchRow>> rowsByProject
            = new(
                StringComparer.Ordinal);

        foreach (var file in Directory
                .EnumerateFiles(
                    resultsDirectory,
                    "*.tsv"))
        {
            if (BatchRow
                    .Read(
                        file) is { } row)
            {
                if (!rowsByProject
                    .TryGetValue(
                        row.ProjectPath,
                        out var rows))
                {
                    rows
                        = new List<BatchRow>();

                    rowsByProject[row.ProjectPath]
                        = rows;
                }

                rows
                    .Add(
                        row);
            }
        }

        Dictionary<string, ProjectEvaluation> evaluations
            = new(
                StringComparer.Ordinal);

        foreach (var request in requests)
        {
            if (rowsByProject
                    .TryGetValue(
                        request.ProjectPath,
                        out var rows)
                && ProjectEvaluationFromRows(request, rows) is { } evaluation)
            {
                evaluations[request.ProjectPath]
                    = evaluation;
            }
        }

        return evaluations;
    }

    // The rows of one project, or null when they are not the picture Evaluate would give: then
    // the project is left to Evaluate.
    private static ProjectEvaluation? ProjectEvaluationFromRows(
        BatchRequest request,
        List<BatchRow> rows)
    {
        if (request
                .DeclaredTargetFrameworks is null)
        {
            // Evaluated as `dotnet build` evaluates it: one evaluation, its own TargetFramework,
            // no TargetFrameworks list (else it is a cross-targeting project the shallow parse did
            // not see, and Evaluate's per-framework calls are the right picture).
            if (rows.Count != 1)
            {
                return null;
            }

            var row
                = rows[0];

            var targetFramework
                = row
                    .Property(
                        MsBuildProperty.TargetFramework);

            if (string
                    .IsNullOrEmpty(
                        targetFramework)
                || !string
                    .IsNullOrEmpty(
                        row
                            .Property(
                                MsBuildProperty.TargetFrameworks)))
            {
                return null;
            }

            return new ProjectEvaluation(
                ProjectFilePath: request.ProjectPath,
                TargetFrameworks: [
                    targetFramework
                ],
                TfmEvaluations: new Dictionary<string, TfmEvaluation>(
                    StringComparer.Ordinal)
                {
                    [targetFramework]
                        = ToTfmEvaluation(
                            row.ToMSBuildResult()),
                });
        }

        // One evaluation per declared framework, and the evaluation's own list must be exactly
        // the declared set, in the order Evaluate would use (the TargetFrameworks property's).
        var declared
            = request
                .DeclaredTargetFrameworks;

        if (rows.Count != declared.Count)
        {
            return null;
        }

        Dictionary<string, TfmEvaluation> tfmEvaluations
            = new(
                StringComparer.Ordinal);

        List<string>? evaluatedList
            = null;

        foreach (var row in rows)
        {
            var targetFramework
                = row
                    .Property(
                        MsBuildProperty.TargetFramework);

            if (string
                    .IsNullOrEmpty(
                        targetFramework)
                || !declared
                    .Contains(
                        targetFramework,
                        StringComparer.Ordinal)
                || !tfmEvaluations
                    .TryAdd(
                        targetFramework,
                        ToTfmEvaluation(
                            row.ToMSBuildResult())))
            {
                return null;
            }

            var list
                = SplitList(
                    row
                        .Property(
                            MsBuildProperty.TargetFrameworks)
                        ?? string.Empty);

            if (evaluatedList is null)
            {
                evaluatedList
                    = list;
            }
            else if (!evaluatedList
                .SequenceEqual(
                    list,
                    StringComparer.Ordinal))
            {
                return null;
            }
        }

        if (evaluatedList is null
            || evaluatedList.Count != declared.Count
            || !evaluatedList
                .All(
                    tfmEvaluations.ContainsKey))
        {
            return null;
        }

        return new ProjectEvaluation(
            ProjectFilePath: request.ProjectPath,
            TargetFrameworks: evaluatedList,
            TfmEvaluations: tfmEvaluations);
    }

    // Maps the parsed JSON DTO to the domain record. MSBuild omits an unset property
    // entirely (so Properties[...] is absent → null here) and emits ImplicitUsings as the
    // string "enable"/"true"/"disable"/"false"; csf normalizes the former two to true.
    private static TfmEvaluation ToTfmEvaluation(
        MSBuildResult msBuildResult)
    {
        var properties
            = msBuildResult
                .Properties
                ?? new Dictionary<string, string>(
                    StringComparer.Ordinal);

        return new TfmEvaluation(
            AssemblyName: PropertyOrNull(
                "AssemblyName",
                properties),
            Compile: ItemFullPaths(
                "Compile",
                msBuildResult),
            DefineConstants: PropertyOrNull(
                MsBuildProperty.DefineConstants,
                properties)
                ?? string.Empty,
            ImplicitUsings: ImplicitUsingsEnabled(
                PropertyOrNull(
                    "ImplicitUsings",
                    properties)),
            LangVersion: PropertyOrNull(
                MsBuildProperty.LangVersion,
                properties),
            Nullable: PropertyOrNull(
                "Nullable",
                properties),
            OutputType: PropertyOrNull(
                "OutputType",
                properties),
            ProjectReferences: ProjectReferenceEntries(
                msBuildResult),
            RootNamespace: PropertyOrNull(
                "RootNamespace",
                properties));
    }

    private static string? PropertyOrNull(
        string name,
        Dictionary<string, string> properties)
        => properties
            .TryGetValue(
                name,
                out var value)
            && value.Length > 0
            ? value
            : null;

    private static List<string> ItemFullPaths(
        string itemType,
        MSBuildResult msBuildResult)
        => Items(
            itemType,
            msBuildResult)
            .Select(item => item.FullPath)
            .Where(
                fullPath =>
                    !string
                        .IsNullOrEmpty(
                            fullPath))
            .Select(fullPath => fullPath!)
            .ToList();

    // `<ImplicitUsings>` is enable | disable | true | false (MSBuild compares it
    // case-insensitively); enable/true → on. Matches ProjectFile.ImplicitUsingsEnabledValue.
    private static bool ImplicitUsingsEnabled(
        string? value)
        => value is not null
            && (value
                .Equals(
                    "enable",
                    StringComparison.OrdinalIgnoreCase)
                || value
                    .Equals(
                        "true",
                        StringComparison.OrdinalIgnoreCase));

    private static List<ProjectReferenceEntry> ProjectReferenceEntries(
        MSBuildResult msBuildResult)
    {
        List<ProjectReferenceEntry> entries
            = new();

        HashSet<string> seenPaths
            = new(
                StringComparer.Ordinal);

        foreach (var item in Items("ProjectReference", msBuildResult))
        {
            AddProjectReferenceEntry(
                entries,
                item,
                seenPaths);
        }

        return entries;
    }

    private static List<MSBuildItem> Items(
        string itemType,
        MSBuildResult msBuildResult)
        => msBuildResult
            .Items is { } items
            && items
                .TryGetValue(
                    itemType,
                    out var typedItems)
            && typedItems is not null
            ? typedItems
            : [];

    private static void AddProjectReferenceEntry(
        List<ProjectReferenceEntry> entries,
        MSBuildItem item,
        HashSet<string> seenPaths)
    {
        if (string
                .IsNullOrEmpty(
                    item.FullPath)
            || !seenPaths
                .Add(
                    item.FullPath))
        {
            return;
        }

        entries
            .Add(
                new ProjectReferenceEntry(
                    Path: item.FullPath,
                    PrivateAssetsAll: IsPrivateAssetsAll(
                        item.PrivateAssets),
                    ReferenceOutputAssembly: !IsReferenceOutputAssemblyFalse(
                        item.ReferenceOutputAssembly)));
    }

    // PrivateAssets="All" (case-insensitive) stops the transitive reference walk at this
    // edge. MSBuild emits the metadata only when set, so an absent value is "not All".
    private static bool IsPrivateAssetsAll(
        string? privateAssets)
        => string
            .Equals(
                privateAssets
                    ?.Trim(),
                "all",
                StringComparison.OrdinalIgnoreCase);

    // ReferenceOutputAssembly="false" (case-insensitive) marks an analyzer / build-only reference
    // whose output assembly is NOT a compile reference. MSBuild emits the metadata only when set, so
    // an absent value means the default (true — reference it normally).
    private static bool IsReferenceOutputAssemblyFalse(
        string? referenceOutputAssembly)
        => string
            .Equals(
                referenceOutputAssembly
                    ?.Trim(),
                "false",
                StringComparison.OrdinalIgnoreCase);

    private static List<string> SplitList(
        string value)
        => value
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries
                    | StringSplitOptions.TrimEntries)
            .ToList();

    // One project of the batch: the frameworks its `<TargetFrameworks>` declares (null for a
    // single-framework project, or when the shallow parse cannot tell) and the directory of
    // the global.json that governs it (null when none does).
    private sealed record BatchRequest(
        string ProjectPath,
        IReadOnlyList<string>? DeclaredTargetFrameworks,
        string? GlobalJsonDirectory)
    {
        public static BatchRequest For(
            string fullProjectPath)
        {
            var projectDirectory
                = Path
                    .GetDirectoryName(
                        fullProjectPath)!;

            IReadOnlyList<string>? declaredTargetFrameworks
                = null;

            try
            {
                declaredTargetFrameworks
                    = ProjectFile
                        .DeclaredTargetFrameworksList(
                            fullProjectPath);
            }
            catch (Exception exception)
            when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or System.Xml.XmlException)
            {
                // No hint: the project is evaluated once, and the evaluation says what it is.
            }

            return new BatchRequest(
                ProjectPath: fullProjectPath,
                DeclaredTargetFrameworks: declaredTargetFrameworks,
                GlobalJsonDirectory: DirectoryWalk
                    .Ancestors(
                        projectDirectory)
                    .FirstOrDefault(
                        directory =>
                            File
                                .Exists(
                                    Path
                                        .Combine(
                                            directory,
                                            "global.json"))));
        }
    }

    // One result file: the lines `project\tPATH`, `prop\tNAME\tVALUE`, `compile\tFULLPATH` and
    // `projref\tFULLPATH\tPRIVATEASSETS\tREFERENCEOUTPUTASSEMBLY` the injected target writes.
    private sealed class BatchRow
    {
        private readonly List<MSBuildItem> _compile
            = new();

        private readonly List<MSBuildItem> _projectReferences
            = new();

        private readonly Dictionary<string, string> _properties
            = new(
                StringComparer.Ordinal);

        public string ProjectPath { get; private set; }
            = string.Empty;

        public string? Property(
            string name)
            => _properties
                .TryGetValue(
                    name,
                    out var value)
                ? value
                : null;

        // Null for a file that is not one the target wrote whole.
        public static BatchRow? Read(
            string file)
        {
            BatchRow row
                = new();

            foreach (var line in File
                    .ReadLines(
                        file))
            {
                var parts
                    = line
                        .Split(
                            '\t');

                switch (parts[0])
                {
                    case Row.Project when parts.Length == Row.ProjectFields:
                    {
                        row
                            .ProjectPath
                            = parts[1];

                        break;
                    }
                    case Row.Prop when parts.Length == Row.PropFields:
                    {
                        row
                            ._properties[parts[1]]
                            = parts[2];

                        break;
                    }
                    case Row.Compile when parts.Length == Row.CompileFields:
                    {
                        row
                            ._compile
                            .Add(
                                new MSBuildItem(
                                    FullPath: parts[1],
                                    PrivateAssets: null));

                        break;
                    }
                    case Row.ProjRef when parts.Length == Row.ProjRefFields:
                    {
                        row
                            ._projectReferences
                            .Add(
                                new MSBuildItem(
                                    FullPath: parts[1],
                                    PrivateAssets: parts[2].Length == 0
                                        ? null
                                        : parts[2],
                                    ReferenceOutputAssembly: parts[3]
                                        .Length
                                        == 0
                                        ? null
                                        : parts[3]));

                        break;
                    }
                    default:
                    {
                        return null;
                    }
                }
            }

            return row.ProjectPath.Length == 0
                ? null
                : row;
        }

        public MSBuildResult ToMSBuildResult()
            => new(
                Items: new Dictionary<string, List<MSBuildItem>>(
                    StringComparer.Ordinal)
                {
                    ["Compile"] = _compile,
                    ["ProjectReference"] = _projectReferences,
                },
                Properties: _properties);
    }

    // The tab-row protocol between EvaluateTargets and BatchRow.Read: a line's tag (its first
    // field) and the number of fields a line with that tag has.
    private static class Row
    {
        public const string Compile
            = "compile";

        public const int CompileFields
            = 2;

        public const string ProjRef
            = "projref";

        public const int ProjRefFields
            = 4;

        public const string Project
            = "project";

        public const int ProjectFields
            = 2;

        public const string Prop
            = "prop";

        public const int PropFields
            = 3;
    }
}

/// <summary>
/// The outcome of <see cref="MSBuildEvaluator.Evaluate"/>: a successful
/// <see cref="Evaluation"/>, or a <see cref="FailureReason"/> when evaluation failed
/// (non-zero exit, unparseable output, timeout, no resolvable TFM, or <c>dotnet</c>
/// missing). Exactly one of the two is non-null; <see cref="IsSuccess"/> distinguishes
/// them. Slice 2's loader falls back to the shallow <see cref="ProjectFile"/> parser on
/// failure.
/// </summary>
public sealed record EvaluationResult(
    ProjectEvaluation? Evaluation,
    string? FailureReason,
    int ProcessesStarted = 0)
{
    public bool IsSuccess
        => Evaluation is not null;

    public static EvaluationResult Failure(
        string failureReason,
        int processesStarted = 0)
        => new(
            Evaluation: null,
            FailureReason: failureReason,
            ProcessesStarted: processesStarted);

    public static EvaluationResult Success(
        ProjectEvaluation projectEvaluation,
        int processesStarted = 0)
        => new(
            Evaluation: projectEvaluation,
            FailureReason: null,
            ProcessesStarted: processesStarted);
}

/// <summary>
/// The outcome of <see cref="MSBuildEvaluator.EvaluateAll"/>: the evaluations that succeeded,
/// by full project path, and the processes the batch started (one per <c>global.json</c> group;
/// none when nothing was batched).
/// </summary>
public sealed record BatchEvaluation(
    IReadOnlyDictionary<string, ProjectEvaluation> Evaluations,
    int ProcessesStarted);

/// <summary>
/// The JSON shape <c>dotnet msbuild -getProperty/-getItem</c> prints when at least two
/// properties or any item is requested: a <c>Properties</c> map and an <c>Items</c> map of
/// item-type → item array. Unmapped metadata keys on each item are ignored by the
/// source-generated deserializer.
/// </summary>
internal sealed record MSBuildResult(
    [property: JsonPropertyName("Items")]
    Dictionary<string, List<MSBuildItem>>? Items,
    [property: JsonPropertyName("Properties")]
    Dictionary<string, string>? Properties);

/// <summary>
/// One MSBuild item from the <c>Items</c> map. csf reads <see cref="FullPath"/> (the
/// absolute path MSBuild resolves via <c>%(FullPath)</c>), the <see cref="PrivateAssets"/>
/// metadata (present only on a <c>ProjectReference</c> that sets it), and
/// <see cref="ReferenceOutputAssembly"/> (a <c>ProjectReference</c> that sets it to <c>false</c>
/// — an analyzer / build-only reference whose output assembly is NOT a compile reference); every
/// other metadata key in the JSON is ignored.
/// </summary>
internal sealed record MSBuildItem(
    [property: JsonPropertyName("FullPath")] string? FullPath,
    [property: JsonPropertyName("PrivateAssets")] string? PrivateAssets,
    [property: JsonPropertyName("ReferenceOutputAssembly")]
    string? ReferenceOutputAssembly = null);

/// <summary>
/// Source-generated JSON context for the <c>dotnet msbuild -getProperty/-getItem</c> output
/// (<see cref="MSBuildResult"/>). Keeps deserialization AOT-safe: no reflection, no
/// <c>RequiresDynamicCode</c>, no IL2026/IL3050 warnings. Mirrors <c>DaemonJsonContext</c>.
/// </summary>
[JsonSerializable(typeof(MSBuildResult))]
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = false,
    WriteIndented = false)]
internal sealed partial class MSBuildEvaluationJsonContext
    : JsonSerializerContext;
