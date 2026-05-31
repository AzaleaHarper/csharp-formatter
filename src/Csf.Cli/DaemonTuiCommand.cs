namespace Csf.Cli;

/// <summary>
/// Composition root for <c>csf daemon --tui</c>. Full implementation lands in
/// a later task; this placeholder verifies the Spectre.Console PackageReference
/// publishes cleanly under AOT.
/// </summary>
public static class DaemonTuiCommand
{
    public static Task<int> RunAsync(
        CancellationToken cancellationToken)
    {
        Spectre.Console.AnsiConsole
            .WriteLine(
                "csf daemon --tui (placeholder)");

        return Task.FromResult(0);
    }
}
