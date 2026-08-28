using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the internal warm/fresh parity that verify mode depends on. Complementary
/// to <c>DaemonInvariantTests</c> (which tests the daemon's wire-level invariant
/// from outside) — this test exercises the two delegates directly. Tracks gitea
/// #203 (warm path silently degraded to <c>--no-workspace</c> semantics when
/// <c>WorkspaceModel</c> was null).
/// </summary>
public class DaemonFormatterWarmFreshParityTests
    : IDisposable
{
    private readonly string _tempDir;

    private readonly WorkspaceSession _workspaceSession;

    public DaemonFormatterWarmFreshParityTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-warm-fresh-parity-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _workspaceSession
            = new WorkspaceSession(
                _tempDir);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        _workspaceSession
            .Dispose();

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Warm_And_Fresh_Produce_Byte_Identical_Output_For_Unused_Usings_With_No_Csproj()
    {
        var fixturePath
            = Path
                .Combine(
                    _tempDir,
                    "sample.cs");

        // Canary for #203: out-of-order unused usings — warm used to skip the
        // unused-using removal rule entirely (WorkspaceModel was null), while
        // fresh ran it via the BCL fallback and removed them.
        await File
            .WriteAllTextAsync(
                fixturePath,
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n");

        var warmDelegate
            = DaemonFormatter
                .Warm(
                    _workspaceSession);

        var freshDelegate
            = DaemonFormatter.Stateless();

        var warmResult
            = await warmDelegate(
                fixturePath,
                true,
                null,
                CancellationToken.None);

        var freshResult
            = await freshDelegate(
                fixturePath,
                true,
                null,
                CancellationToken.None);

        Assert
            .Equal(
                freshResult.FormattedText,
                warmResult.FormattedText);

        Assert
            .Equal(
                freshResult.Status,
                warmResult.Status);
    }
}
