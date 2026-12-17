using System.Collections.Concurrent;
using Csf.Domain;

namespace Csf.Workspace.Loading;

/// <summary>
/// What one csf run keeps of what it reads from disk: each project's shallow parse, and the
/// file times the restore check asks for again and again. A run holds a scope for as long as it
/// lasts, and its async flow sees it; outside a scope nothing is kept. A daemon serves many runs
/// from one process, so anything kept past its run shows a later run a file as it was: a project
/// that came to reference the formatted one stayed hidden from the repository scan, and the
/// calls it makes were left passing their arguments in the old order. What a run reads from its
/// environment is read when it begins, for the same reason: a daemon applies each client's
/// environment to the run it serves, and a value read once per process would be the first
/// client's for good. What a run says once, and what it counts for its diagnostics, is the
/// run's as well: a warning said once per process reaches the daemon's first client and nobody
/// after, and a count that runs on across runs reports the whole boot, not the run.
/// </summary>
public sealed class RunScope
    : IDisposable
{
    private static readonly AsyncLocal<RunScope?> Current
        = new();

    private readonly RunScope? _outer;

    // The keys of what the run has already said on stderr, so a thing is said once.
    private readonly ConcurrentDictionary<string, byte> _said
        = new(
            StringComparer.Ordinal);

    private RunScope(
        RunScope? outer)
    {
        _outer
            = outer;

        DotnetExecutable
            = new Lazy<string>(
                DotnetInstallation.ResolveExecutable);

        DebugReferences
            = SwitchIsOn(
                "CSF_DEBUG_REFS");
    }

    internal static RunScope? Active
        => Current
            .Value;

    // CSF_DEBUG_REFS=1 as the run began: the loader then names each reference that fails to
    // resolve (ProjectLoader.ReportUnresolvedReference).
    internal bool DebugReferences { get; }

    // The dotnet to run MSBuild with, found on the run's PATH and DOTNET_ROOT the first time
    // the run asks (DotnetInstallation.Executable).
    internal Lazy<string> DotnetExecutable { get; }

    // A file's last-write time, or null when it did not exist when first asked about.
    internal ConcurrentDictionary<string, DateTime?> LastWriteTimes { get; }
        = new(StringComparer.Ordinal);

    internal ConcurrentDictionary<string, ProjectFile> ParsedProjects { get; }
        = new(StringComparer.Ordinal);

    /// <summary>
    /// Begins the scope of a run in this async flow; disposing it ends the scope. The run's
    /// diagnostics switches (<see cref="PerfTimers.Enabled"/>,
    /// <see cref="WorkspacePhaseTimers.Enabled"/>, <see cref="DebugReferences"/>) are read from
    /// the environment here, and the counts those diagnostics report start from zero.
    /// </summary>
    public static RunScope Begin()
    {
        RunScope scope
            = new(
                Current.Value);

        Current
            .Value
            = scope;

        PerfTimers.BeginRun();

        WorkspacePhaseTimers.BeginRun();

        MSBuildEvaluator.BeginRun();

        return scope;
    }

    public void Dispose()
        => Current.Value = _outer;

    /// <summary>
    /// Whether the run has not yet said the thing <paramref name="key"/> stands for, marking it
    /// said: the caller then says it, and a later call with the key in the same run gets false.
    /// Outside a run nothing is remembered, so everything is said.
    /// </summary>
    internal static bool NotYetSaid(
        string key)
        => Active is not { } runScope
            || runScope
                ._said
                .TryAdd(
                    key,
                    0);

    /// <summary>Whether the environment variable <paramref name="name"/> is <c>1</c> now.</summary>
    internal static bool SwitchIsOn(
        string name)
        => string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        name),
                "1",
                StringComparison.Ordinal);
}
