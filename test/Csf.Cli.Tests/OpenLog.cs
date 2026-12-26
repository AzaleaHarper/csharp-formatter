namespace Csf.Cli.Tests;

/// <summary>
/// Reads the log of a daemon that still has it open for writing: on Windows a reader that
/// does not allow the writer, as <see cref="File.ReadAllText(string)"/> does not, is refused.
/// </summary>
internal static class OpenLog
{
    public static async Task<string> ReadAsync(
        string path)
    {
        await using FileStream log
            = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);

        using StreamReader reader
            = new(log);

        return await reader.ReadToEndAsync();
    }
}
