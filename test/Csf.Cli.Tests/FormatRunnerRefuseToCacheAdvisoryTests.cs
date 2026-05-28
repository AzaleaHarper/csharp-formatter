using Csf.Cli;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the contract for <see cref="FormatRunner.FireRefuseToCacheAdvisoryOnce"/> —
/// the once-per-run stderr advisory that fires when a CrossFile rule is enabled but
/// no workspace fingerprint is available (closes #184).
///
/// The advisory never fires in production today because no rule declares
/// <c>RuleScope.CrossFile</c>; the wiring exists so that the day a CrossFile rule
/// lands, users running <c>--no-workspace</c> or against a degraded workspace see
/// a one-line stderr explanation of why their cache appears disabled.
/// </summary>
/// <remarks>
/// Tests mutate <see cref="FormatRunner.RefuseToCacheAdvisorySink"/> + the
/// process-scope dedup flag and must run serialised. Wired to the assembly's
/// <c>ActiveWorkspaceCollection</c> for that reason — its
/// <c>DisableParallelization</c> contract is the right vehicle, even though
/// this advisory does not itself touch <see cref="Csf.Workspace.SemanticModelProvider"/>.
/// </remarks>
[Collection("ActiveWorkspace")]
public sealed class FormatRunnerRefuseToCacheAdvisoryTests
    : IDisposable
{
    private readonly Action<string> _originalSink;

    public FormatRunnerRefuseToCacheAdvisoryTests()
    {
        _originalSink
            = FormatRunner
                .RefuseToCacheAdvisorySink;

        FormatRunner
            .ResetRefuseToCacheAdvisoryStateForTesting();
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

        FormatRunner
            .RefuseToCacheAdvisorySink
            = _originalSink;

        FormatRunner
            .ResetRefuseToCacheAdvisoryStateForTesting();
    }

    [Fact]
    public void Advisory_Fires_Exactly_Once_On_Repeated_Calls()
    {
        // The dedup contract: parallel format loop may call this from multiple files
        // in the same run, but the user must only see ONE stderr line. Subsequent
        // calls are no-ops.
        var capturedMessages
            = new List<string>();

        FormatRunner
            .RefuseToCacheAdvisorySink
            = capturedMessages.Add;

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        Assert.Single(
            capturedMessages);
    }

    [Fact]
    public void Advisory_Message_Mentions_Cross_File_And_Cache_Disabled()
    {
        // Content check: the message must be actionable. A user reading it should
        // be able to identify the trigger (CrossFile rule) and the consequence
        // (cache disabled). Locks the wording's intent without pinning the exact
        // sentence (small variations are acceptable; the keywords are not).
        var capturedMessages
            = new List<string>();

        FormatRunner
            .RefuseToCacheAdvisorySink
            = capturedMessages.Add;

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        var message
            = Assert.Single(
                capturedMessages);

        Assert.Contains(
            "cross-file",
            message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "cache",
            message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResetRefuseToCacheAdvisoryStateForTesting_Allows_Re_Fire()
    {
        // The test seam: ensures the dedup flag can be cleared between tests so
        // each test starts from a clean state. Without this, a single test in
        // the test run would fire the advisory and every subsequent test would
        // observe an empty capture buffer.
        var capturedMessages
            = new List<string>();

        FormatRunner
            .RefuseToCacheAdvisorySink
            = capturedMessages.Add;

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        Assert.Single(
            capturedMessages);

        FormatRunner
            .ResetRefuseToCacheAdvisoryStateForTesting();

        FormatRunner
            .FireRefuseToCacheAdvisoryOnce();

        Assert.Equal(
            2,
            capturedMessages.Count);
    }
}
