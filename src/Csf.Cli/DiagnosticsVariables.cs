namespace Csf.Cli;

/// <summary>
/// The environment variables that turn on csf's diagnostics. A run that sets one runs in its
/// own process, never in the daemon: the pipeline reads some of them once per process, and
/// adds its timings up across the runs of one process.
/// </summary>
internal static class DiagnosticsVariables
{
    public static IReadOnlyList<string> Names { get; }
        = [
            "CSF_DEBUG_DUMP_BROKEN",
            "CSF_DEBUG_REFS",
            "CSF_FINE_TIMINGS",
            "CSF_PHASE_TIMINGS",
            "CSF_REORDER_DIAG",
            "CSF_REORDER_SEQ",
            "CSF_VERIFY_PLAN",
        ];

    public static bool AnySet(
        IReadOnlyDictionary<string, string> environment)
        => Names
            .Any(
                name =>
                    environment
                        .TryGetValue(
                            name,
                            out var value)
                    && value.Length > 0);
}
