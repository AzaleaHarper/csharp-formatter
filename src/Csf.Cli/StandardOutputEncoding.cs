using System.Text;

namespace Csf.Cli;

/// <summary>
/// The encoding of the answer of <c>--stdin</c> on csf's standard output: UTF-8 without a
/// byte order mark, as <see cref="StandardInputSource"/> reads the buffer, when the output
/// goes to a pipe or a file. The console's own encoding (a Windows code page, a Latin-1
/// locale) cannot hold every character, and an editor reads the pipe as UTF-8. A terminal
/// keeps its encoding and shows what it can.
/// </summary>
internal static class StandardOutputEncoding
{
    /// <summary>
    /// Puts a UTF-8 writer in place of <see cref="Console.Out"/> when stdout is redirected.
    /// </summary>
    public static void UseUtf8WhenRedirected()
    {
        if (!Console.IsOutputRedirected)
        {
            return;
        }

        Console.SetOut(
            new StreamWriter(
                Console.OpenStandardOutput(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            });
    }
}
