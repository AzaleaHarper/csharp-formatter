namespace Csf.Cli;

/// <summary>
/// Awaitable source of console key presses, so the TUI input loop can be driven from a
/// queue in tests.
/// </summary>
internal interface IKeyReader
{
    Task<ConsoleKeyInfo> ReadKeyAsync(
        CancellationToken cancellationToken);
}

/// <summary>
/// The console's keys. Polls <see cref="Console.KeyAvailable"/> because
/// <see cref="Console.ReadKey(bool)"/> itself cannot be cancelled.
/// </summary>
internal sealed class ConsoleKeyReader
    : IKeyReader
{
    public async Task<ConsoleKeyInfo> ReadKeyAsync(
        CancellationToken cancellationToken)
    {
        while (!Console.KeyAvailable)
        {
            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            50),
                    cancellationToken);
        }

        return Console
            .ReadKey(
                intercept: true);
    }
}
