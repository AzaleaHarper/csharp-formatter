using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// A <see cref="WorkspaceSession"/> loads again when the environment changed between two
/// uses. The test sets a process-wide variable, so it runs in the serialized
/// <see cref="ProcessEnvironmentCollection"/>.
/// </summary>
[Collection("ProcessEnvironment")]
public sealed class WorkspaceSessionEnvironmentTests
    : IDisposable
{
    private readonly string _root;

    private readonly WorkspaceSession _session;

    public WorkspaceSessionEnvironmentTests()
    {
        _root
            = Directory.CreateTempSubdirectory(
                "csf-session-env-")
                .FullName;

        _session
            = new WorkspaceSession(
                _root);
    }

    [Fact]
    public void A_Changed_Environment_Loads_Again()
    {
        var name
            = $"CSF_TEST_WARM_{Guid.NewGuid():N}";

        try
        {
            Use();

            Environment.SetEnvironmentVariable(
                name,
                "1");

            var warmWorkspace
                = Use();

            Assert.Equal(
                WorkspaceUse.Loaded,
                warmWorkspace.Use);

            Assert.Equal(
                "the environment changed",
                warmWorkspace.Reason);

            Assert.Equal(
                2,
                _session.LoadCountForTesting);
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                name,
                null);
        }
    }

    private WarmWorkspace Use()
        => _session
            .Use(
                [
                    _root,
                ],
                _ => LoadResult.FileOnly,
                SolutionLocator.Locate(
                    [
                        _root,
                    ]));

    public void Dispose()
    {
        _session
            .Dispose();

        Directory.Delete(
            _root,
            recursive: true);
    }
}
