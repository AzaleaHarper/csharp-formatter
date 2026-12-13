using Csf.Cli;
using Csf.Domain;
using Csf.Workspace;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Byte-identical invariant gate: asserts that formatting via the daemon
/// produces the exact same text as a direct one-shot <see cref="FormatRunner"/>
/// call for every fixture. If this test fails, the daemon's output has diverged
/// from the in-process CLI — a correctness violation.
/// </summary>
public class DaemonInvariantTests
    : IAsyncDisposable
{
    /// <summary>
    /// Fixture inputs: (name, source). Mix of inputs that need formatting and inputs
    /// that are already in canonical csf form (no-workspace mode). Tests both paths
    /// through the daemon — changed and nochange — in the invariant harness.
    /// </summary>
    private static readonly IReadOnlyList<(string Name, string Source)>
        Fixtures =
        [
            // Inputs that need formatting (will be changed).
            (
                "trailing-whitespace",
                "namespace Foo;\n\npublic class Bar  \n{\n}\n"),
            (
                "using-sort",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n"),
            (
                "expanded-braces",
                "namespace Foo;\n\npublic class Bar\n{\n}\n"),
            // Inputs already in csf canonical form (no-workspace mode): nochange.
            (
                "already-formatted-class",
                "namespace Foo;\n\npublic class Bar { }\n"),
            (
                "method",
                "namespace Foo;\n\npublic class Bar\n{\n    public void Baz()\n    {\n    }\n}\n"),
            (
                "property",
                "namespace Foo;\n\npublic class Bar\n{\n    public int X { get; set; }\n}\n"),
            (
                "field",
                "namespace Foo;\n\npublic class Bar\n{\n    private int _x;\n}\n"),
            (
                "single-statement-method",
                "namespace Foo;\n\npublic class Bar\n{\n    public int Compute() => 42;\n}\n"),
        ];

    private readonly CancellationTokenSource _cts
        = new();

    private readonly DaemonServer _server;

    private readonly Task _serverTask;

    private readonly string _socketPath;

    private readonly string _tempDir;

    public DaemonInvariantTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-invariant-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "invariant.sock");

        _server
            = new DaemonServer(
                StatelessFormatDelegateAsync,
                _socketPath,
                _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts.Token);
    }

    /// <summary>
    /// Whitespace invariant: all three non-default whitespace settings combined.
    /// <c>end_of_line = crlf</c> + <c>charset = utf-8-bom</c> + <c>insert_final_newline = false</c>,
    /// on a CRLF file (csf keeps a file's own line endings; end_of_line alone does not
    /// convert an LF file, see LineEndings).
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_For_AllThree_Whitespace_Overrides()
    {
        await WaitForSocketAsync();

        var daemonResponse
            = await AssertWhitespaceInvariantAsync(
                editorconfig: "[*.cs]\nend_of_line = crlf\ncharset = utf-8-bom\ninsert_final_newline = false\n",
                fixtureName: "all-three-fixture",
                source: "namespace Foo;\r\n\r\npublic class Bar { }\r\n");

        Assert
            .Equal(
                "crlf",
                daemonResponse.EndOfLine);

        Assert
            .Equal(
                true,
                daemonResponse.Utf8Bom);

        Assert
            .Equal(
                false,
                daemonResponse.InsertFinalNewline);
    }

    private async Task WaitForSocketAsync()
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        10));

        while (!File
            .Exists(
                _socketPath))
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource.Token);
        }
    }

    // Writes the fixture and .editorconfig into a fresh sub-directory (so the editorconfig
    // resolver picks it up for exactly this file), formats via both paths, asserts text
    // identity, and returns the daemon response for further whitespace-metadata assertions.
    private async Task<DaemonResponse> AssertWhitespaceInvariantAsync(
        string editorconfig,
        string fixtureName,
        string source)
    {
        var subDir
            = Path
                .Combine(
                    _tempDir,
                    fixtureName);

        Directory
            .CreateDirectory(
                subDir);

        File
            .WriteAllText(
                Path
                    .Combine(
                        subDir,
                        ".editorconfig"),
                editorconfig);

        var filePath
            = Path
                .Combine(
                    subDir,
                    "fixture.cs");

        File
            .WriteAllText(
                filePath,
                source);

        // (a) Direct one-shot FormatRunner with captureText:true and the per-file resolver.
        var csfConfigResolver
            = CsfConfigResolver
                .ForScope(
                    [
                        filePath
                    ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    filePath);

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: csfOptions.ReorderMembers,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    cancellationToken: default,
                    captureText: true,
                    checkOnly: true,
                    path: filePath,
                    useWorkspace: false);

        Assert
            .NotEqual(
                FormatStatus.Errored,
                formatResult.Status);

        var directText
            = formatResult
                .FormattedText;

        Assert
            .NotNull(
                directText);

        // (b) Via the daemon.
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: true,
                Op: DaemonOp.Format,
                Path: filePath,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .NotEqual(
                DaemonStatus.Errored,
                daemonResponse.Status);

        var daemonText
            = daemonResponse
                .Text;

        Assert
            .NotNull(
                daemonText);

        // Byte-identical: daemon text must match the direct FormatRunner finalized text.
        Assert
            .Equal(
                directText,
                daemonText);

        return daemonResponse;
    }

    /// <summary>
    /// Whitespace invariant: <c>end_of_line = crlf</c> on an LF file. csf keeps the
    /// file's LF (the setting decides only for a file with no line break yet), in the
    /// daemon exactly as in the one-shot CLI.
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_For_Crlf_Editorconfig_On_Lf_File()
    {
        await WaitForSocketAsync();

        var daemonResponse
            = await AssertWhitespaceInvariantAsync(
                editorconfig: "[*.cs]\nend_of_line = crlf\n",
                fixtureName: "crlf-setting-lf-fixture",
                source: "namespace Foo;\n\npublic class Bar  \n{\n}\n");

        Assert
            .Null(
                daemonResponse.EndOfLine);
    }

    /// <summary>
    /// Whitespace invariant: a CRLF file (a Windows checkout), no setting.
    /// Daemon and direct FormatRunner must produce identical CRLF text, and the daemon
    /// must report the CRLF it kept so the client writes the text verbatim.
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_For_Crlf_File()
    {
        await WaitForSocketAsync();

        var daemonResponse
            = await AssertWhitespaceInvariantAsync(
                editorconfig: "[*.cs]\nindent_size = 4\n",
                fixtureName: "crlf-fixture",
                source: "namespace Foo;\r\n\r\n/// <summary>\r\n/// Two\r\n/// lines.\r\n/// </summary>\r\npublic class Bar  \r\n{\r\n}\r\n");

        Assert
            .Equal(
                "crlf",
                daemonResponse.EndOfLine);
    }

    /// <summary>
    /// Whitespace invariant: <c>insert_final_newline = false</c>.
    /// Daemon and direct FormatRunner must produce identical text without trailing newline.
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_For_NoFinalNewline_Editorconfig()
    {
        await WaitForSocketAsync();

        var daemonResponse
            = await AssertWhitespaceInvariantAsync(
                editorconfig: "[*.cs]\ninsert_final_newline = false\n",
                fixtureName: "no-final-newline-fixture",
                source: "namespace Foo;\n\npublic class Bar { }\n");

        Assert
            .Equal(
                false,
                daemonResponse.InsertFinalNewline);

        Assert
            .DoesNotContain(
                "\n",
                daemonResponse
                    .Text!
                    .Substring(
                        daemonResponse.Text.Length - 1));
    }

    /// <summary>
    /// Whitespace invariant: <c>charset = utf-8-bom</c>.
    /// Daemon and direct FormatRunner must produce identical text (BOM is in encoding, not string).
    /// The response must carry <c>utf8Bom = true</c> so the client writes the BOM.
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_For_Utf8Bom_Editorconfig()
    {
        await WaitForSocketAsync();

        var daemonResponse
            = await AssertWhitespaceInvariantAsync(
                editorconfig: "[*.cs]\ncharset = utf-8-bom\n",
                fixtureName: "bom-fixture",
                source: "namespace Foo;\n\npublic class Bar { }\n");

        Assert
            .Equal(
                true,
                daemonResponse.Utf8Bom);
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        await _cts
            .CancelAsync();

        try
        {
            await _serverTask
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));
        }
        catch (OperationCanceledException)
        {
            // Expected.
        }
        catch (Exception)
        {
            // Best-effort cleanup.
        }

        _cts
            .Dispose();

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    /// <summary>
    /// For each fixture: format via (a) the one-shot FormatRunner (captureText)
    /// and (b) the daemon, then assert the resulting texts are byte-identical.
    /// </summary>
    [Fact]
    public async Task Daemon_Output_Is_Byte_Identical_To_Direct_FormatRunner()
    {
        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        foreach (var (name, source) in Fixtures)
        {
            var filePath
                = WriteFile(
                    source,
                    $"{name}.cs");

            // (a) Direct one-shot FormatRunner with captureText:true.
            // useWorkspace: false — no real workspace is available in the temp dir,
            // and the daemon also effectively runs without a workspace in Phase 1
            // (stateless load). Both sides use the same mode so the comparison is valid.
            FormatRunner formatRunner
                = new();

            var formatResult
                = await formatRunner
                    .FormatAsync(
                        cancellationToken: default,
                        captureText: true,
                        checkOnly: true,
                        path: filePath,
                        useWorkspace: false);

            Assert
                .NotEqual(
                    FormatStatus.Errored,
                    formatResult.Status);

            var directText
                = formatResult
                    .FormattedText;

            Assert
                .NotNull(
                    directText);

            // (b) Via the daemon
            DaemonRequest daemonRequest
                = new(
                    Check: true,
                    Op: DaemonOp.Format,
                    Path: filePath,
                    Workspace: null);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        daemonRequest);

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    daemonResponse.Status);

            var daemonText
                = daemonResponse
                    .Text;

            Assert
                .NotNull(
                    daemonText);

            // Byte-identical assertion — the daemon's output must exactly match the
            // direct FormatRunner output for the same on-disk input.
            Assert
                .Equal(
                    directText,
                    daemonText);
        }
    }

    private string WriteFile(
        string content,
        string name)
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    name);

        File
            .WriteAllText(
                path,
                content);

        return path;
    }

    private static DaemonFormatResult FormatSuccess(
        DaemonFormatStatus daemonFormatStatus,
        string? formattedText,
        WhitespaceOptions whitespace)
        => new(
            EndOfLine: whitespace.LineEnding == LineEnding.Crlf
                ? "crlf"
                : null,
            ErrorMessage: null,
            FormattedText: formattedText,
            InsertFinalNewline: whitespace
                .InsertFinalNewline
                ? null
                : false,
            Status: daemonFormatStatus,
            Utf8Bom: whitespace
                .Utf8Bom
                ? true
                : null);

    /// <summary>
    /// Stateless format delegate for DaemonServer: builds a fresh FormatRunner per call.
    /// Used consistently in both the direct-runner path and the daemon path so the
    /// invariant comparison is valid.
    /// </summary>
    private static async Task<DaemonFormatResult> StatelessFormatDelegateAsync(
        string absolutePath,
        bool checkOnly,
        string? workspaceHint,
        CancellationToken cancellationToken)
    {
        // workspaceHint ignored — invariant test stub uses a single workspace root.
        _
            = workspaceHint;

        var csfConfigResolver
            = CsfConfigResolver
                .ForScope(
                    [
                        absolutePath
                    ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    absolutePath);

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: csfOptions.ReorderMembers,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    cancellationToken: cancellationToken,
                    captureText: true,
                    checkOnly: checkOnly,
                    path: absolutePath,
                    useWorkspace: false);

        return formatResult
            .Status switch
        {
            FormatStatus.Changed => FormatSuccess(
                DaemonFormatStatus.Changed,
                formatResult.FormattedText,
                formatResult.Whitespace ?? csfOptions.Whitespace),
            FormatStatus.NoChange => FormatSuccess(
                DaemonFormatStatus.NoChange,
                formatResult.FormattedText,
                formatResult.Whitespace ?? csfOptions.Whitespace),
            _ => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: formatResult.ErrorMessage,
                FormattedText: null,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Errored,
                Utf8Bom: null),
        };
    }
}
