using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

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
        "DefineConstants",
        "ImplicitUsings",
        "LangVersion",
        "Nullable",
        "OutputType",
        "RootNamespace",
    ];

    private static int _processCount;

    /// <summary>
    /// How many <c>dotnet msbuild</c> processes this process has started for evaluation: one
    /// per single-TFM project, one plus one per framework for a multi-TFM project. Tests pin
    /// the count; the <c>CSF_PHASE_TIMINGS=1</c> loader detail line reports it.
    /// </summary>
    public static int ProcessCount
        => Volatile
            .Read(
                ref _processCount);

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
                            "TargetFrameworks",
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
                    "TargetFrameworks",
                    "TargetFramework",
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
                "TargetFrameworks",
                properties);

        if (targetFrameworks is not null)
        {
            return SplitList(
                targetFrameworks);
        }

        var targetFramework
            = PropertyOrNull(
                "TargetFramework",
                properties);

        return targetFramework is null
            ? []
            : [
                targetFramework
            ];
    }

    private static List<string> SplitList(
        string value)
        => value
            .Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries
                    | StringSplitOptions.TrimEntries)
            .ToList();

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
                processStartInfo);
        }
        catch (Exception exception)
        when (exception is System.ComponentModel.Win32Exception
            or InvalidOperationException)
        {
            // `dotnet` is not on PATH, or the process could not be started.
            return (
                "Could not start the 'dotnet' process for MSBuild evaluation.",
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
                "dotnet")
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

    private static (string? Reason, string? StandardOutput) RunToCompletion(
        ProcessStartInfo processStartInfo)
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
                (int)EvaluationTimeout
                    .TotalMilliseconds))
        {
            KillProcess(
                process);

            return (
                $"MSBuild evaluation timed out after {EvaluationTimeout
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
                "DefineConstants",
                properties)
                ?? string.Empty,
            ImplicitUsings: ImplicitUsingsEnabled(
                PropertyOrNull(
                    "ImplicitUsings",
                    properties)),
            LangVersion: PropertyOrNull(
                "LangVersion",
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
