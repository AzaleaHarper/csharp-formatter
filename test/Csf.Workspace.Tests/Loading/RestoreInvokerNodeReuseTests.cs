using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// 2026-12-14: restoring a two-project solution with MSBUILDENSURESTDOUTFORTASKPROCESSES=1
/// in the environment (dotnet test gives it to the test host, so every end-to-end test that
/// restores has it) left an MSBuild node alive for reuse that held the restore's output
/// open, and csf waited on it for minutes: still waiting at a 60-second timeout, where the
/// same restore without the variable took 2 seconds.
/// </summary>
public sealed class RestoreInvokerNodeReuseTests
{
    private const string Variable
        = "MSBUILDENSURESTDOUTFORTASKPROCESSES";

    [Fact]
    public async Task Restoring_A_Solution_From_A_Build_Started_Process_Returns()
    {
        var root
            = Directory
                .CreateTempSubdirectory(
                    "csf-restore-node-reuse-")
                .FullName;

        var previous
            = Environment
                .GetEnvironmentVariable(
                    Variable);

        Environment
            .SetEnvironmentVariable(
                Variable,
                "1");

        try
        {
            Write(
                "lib/Lib.csproj",
                root,
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");

            Write(
                "app/App.csproj",
                root,
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="../lib/Lib.csproj" /></ItemGroup></Project>""");

            var solution
                = Write(
                    "All.slnx",
                    root,
                    """<Solution><Project Path="lib/Lib.csproj" /><Project Path="app/App.csproj" /></Solution>""");

            var restore
                = Task
                    .Run(
                        () =>
                            RestoreInvoker
                                .Restore(
                                    solution)
                                .Succeeded);

            bool restored;

            try
            {
                restored
                    = await restore
                        .WaitAsync(
                            TimeSpan
                                .FromSeconds(
                                    90));
            }
            catch (TimeoutException)
            {
                Assert
                    .Fail(
                        "the restore did not return within 90 seconds");

                throw;
            }

            Assert
                .True(
                    restored);
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    Variable,
                    previous);

            Directory
                .Delete(
                    root,
                    recursive: true);
        }
    }

    private static string Write(
        string relativePath,
        string root,
        string text)
    {
        var path
            = Path
                .Combine(
                    root,
                    relativePath);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        path)!);

        File
            .WriteAllText(
                path,
                text);

        return path;
    }
}
