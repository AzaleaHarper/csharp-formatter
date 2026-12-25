using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The encoding of the answer of <c>csf --stdin</c>, in processes: UTF-8 without a byte
/// order mark, as the buffer came, whatever the console would encode. The runs get a
/// Latin-1 locale; on Windows the console's code page stands in for it.
/// </summary>
[Collection("DaemonParity")]
public sealed class StandardInputEncodingProcessTests
    : IAsyncLifetime
{
    // Two, three and four bytes a character in UTF-8; a Latin-1 console holds the first only.
    private const string Text
        = "caf\u00e9 \u2192 \u65e5\u672c \U0001F600";

    private const string FormattedSource
        = $"public class C\n{{\n    public const string S\n        = \"{Text}\";\n}}\n";

    private const string UnformattedSource
        = $"public class C{{public const string S=\"{Text}\";}}";

    private static readonly byte[] ByteOrderMark
        =
        [
            0xEF,
            0xBB,
            0xBF,
        ];

    private static readonly Dictionary<string, string> Latin1Locale
        = new()
        {
            ["LC_ALL"] = "en_US.ISO-8859-1",
        };

    private static readonly UTF8Encoding Utf8
        = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-stdin-encoding-")
            .FullName;

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string Work
        => Path.Combine(
            _root,
            "work");

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess.RunAsync(
                _root,
                [
                    "daemon",
                    "--stop",
                ],
                RuntimeDirectory);
        }
        catch (TimeoutException)
        {
        }

        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory));

        Directory.Delete(
            _root,
            recursive: true);
    }

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(RuntimeDirectory);

        Directory.CreateDirectory(Work);

        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_Answer_Is_Utf8_Without_A_Mark_Whatever_The_Console_Encodes(
        bool throughTheDaemon)
    {
        byte[] standardInput
            =
            [
                ..ByteOrderMark,
                ..Utf8.GetBytes(UnformattedSource),
            ];

        string[] arguments
            = throughTheDaemon
            ? [
                "--stdin",
                "C.cs",
            ]
            : [
                "--no-daemon",
                "--stdin",
                "C.cs",
            ];

        var run
            = await CsfProcess.RunBytesAsync(
                Work,
                arguments,
                RuntimeDirectory,
                standardInput,
                Latin1Locale);

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            Convert.ToHexString(
                Utf8.GetBytes(FormattedSource)),
            Convert.ToHexString(run.StandardOutput));

        Assert.Equal(
            throughTheDaemon
                ? 1
                : 0,
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory)
                .Count);
    }
}
