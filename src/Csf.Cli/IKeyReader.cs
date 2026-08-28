namespace Csf.Cli;

/// <summary>
/// Awaitable source of console key presses. Abstracts <see cref="Console.ReadKey(bool)"/>
/// + <see cref="Console.KeyAvailable"/> so the TUI input loop can be driven by tests
/// via a queued double, while production uses <see cref="ConsoleKeyReader"/>.
/// </summary>
internal interface IKeyReader
{
    Task<ConsoleKeyInfo> ReadKeyAsync(
        CancellationToken cancellationToken);
}

/// <summary>
/// Production <see cref="IKeyReader"/>. Polls <see cref="Console.KeyAvailable"/>
/// on a 50ms tick so the read respects cancellation, then calls
/// <see cref="Console.ReadKey(bool)"/> with <c>intercept: true</c>.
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
