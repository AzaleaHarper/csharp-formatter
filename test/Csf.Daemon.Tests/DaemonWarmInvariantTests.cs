using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Byte-identical invariant gate for the WARM daemon path (Phase 2 — sibling of
/// <see cref="DaemonInvariantTests"/>, which exercises the STATELESS delegate). Asserts
/// that <see cref="DaemonFormatter.Warm"/> with a live <see cref="WorkspaceSession"/>
/// produces byte-for-byte the same output as a direct in-process <see cref="FormatRunner"/>
/// call across every base fixture. If this test fails, the warm session has diverged
/// from the cold one — a correctness violation introduced by session-caching changes
/// (LoadSession / Snapshot / Invalidate / the cached <c>WorkspaceFingerprint</c>).
/// </summary>
/// <remarks>
/// <para>
/// Closes #176 for the base-fixture scope. The four whitespace-override fixtures from
/// the stateless <see cref="DaemonInvariantTests"/> suite (CRLF, NoFinalNewline, BOM,
/// combined) are intentionally NOT mirrored here. Those tests write a per-fixture
/// <c>.editorconfig</c> into a fresh sub-directory AFTER the daemon's server has
/// started. The stateless path tolerates that because it builds a fresh
/// <c>CsfConfigResolver.ForScope([filePath])</c> per request; the warm path builds the
/// resolver ONCE at <see cref="WorkspaceSession.LoadSession"/> time and would not pick
/// up the late-written <c>.editorconfig</c> until the session is invalidated. That is
/// a real-but-narrow warm-path limitation (sibling-file tracking is Phase 3 — issue
/// #154); it is outside #176's byte-identical scope.
/// </para>
/// </remarks>
public class DaemonWarmInvariantTests
    : IAsyncDisposable
{
    /// <summary>
    /// Same fixture set as the stateless suite (see <see cref="DaemonInvariantTests"/>),
    /// duplicated by design: each suite is the byte-identical guard for its own daemon
    /// code path; touching one set must not silently re-shape the other's expectations.
    /// </summary>
    private static readonly IReadOnlyList<(string Name, string Source)>
        Fixtures =
        [
            (
                "trailing-whitespace",
                "namespace Foo;\n\npublic class Bar  \n{\n}\n"),
            (
                "using-sort",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n"),
            (
                "expanded-braces",
                "namespace Foo;\n\npublic class Bar\n{\n}\n"),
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

    private readonly WorkspaceSession _session;

    private readonly string _socketPath;

    private readonly string _tempDir;

    public DaemonWarmInvariantTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-warm-invariant-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "warm-invariant.sock");

        _session
            = new WorkspaceSession(
                _tempDir);

        // Internal test ctor: explicit socketPath, no sessionInfo / sessionInvalidate
        // wiring — the warm format path only needs the format delegate to invoke
        // DaemonFormatter.Warm(_session). Ping metadata and op:reload are exercised
        // separately by WorkspaceSessionTests / WorkspaceSessionInvalidateTests.
        _server
            = new DaemonServer(
                DaemonFormatter
                    .Warm(
                        _session),
                _socketPath,
                _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts.Token);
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

        _session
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
    /// For each fixture: format via (a) the one-shot <see cref="FormatRunner"/>
    /// (captureText: true) and (b) the warm daemon, then assert the resulting
    /// texts are byte-identical. The temp dir contains no project, so both
    /// sides effectively run in file-only mode — the comparison is valid by
    /// construction.
    /// </summary>
    [Fact]
    public async Task Warm_Daemon_Output_Is_Byte_Identical_To_Direct_FormatRunner()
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

            FormatRunner formatRunner
                = new();

            // useWorkspace: true matches the one-shot CLI default (CommandLine.cs:83
            // — there is no --no-workspace flag; useWorkspace defaults to true and the
            // daemon CLI exposes no toggle for it). The warm daemon now invokes
            // FormatRunner with useWorkspace: true regardless of WorkspaceModel
            // (gitea #203 fix), so the direct baseline must match. With no .csproj
            // in _tempDir, both sides fall back to SemanticModelProvider's BCL-only
            // compilation by the same code path.
            var formatResult
                = await formatRunner
                    .FormatAsync(
                        cancellationToken: default,
                        captureText: true,
                        checkOnly: true,
                        path: filePath,
                        useWorkspace: true);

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

            // Byte-identical: the warm daemon output must exactly match the direct
            // FormatRunner output for the same on-disk input. The session cache
            // (WorkspaceModel + WorkspaceFingerprint + CsfConfigResolver) must not
            // perturb the formatted bytes for any of the base fixtures.
            Assert
                .Equal(
                    directText,
                    daemonText);
        }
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
}
