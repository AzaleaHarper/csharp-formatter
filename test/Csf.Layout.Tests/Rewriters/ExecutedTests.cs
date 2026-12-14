using Xunit;
using Xunit.Sdk;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ExecutedTests
{
    [Fact]
    public void Fails_A_Probe_That_Does_Not_Compile_With_Its_Errors()
    {
        var failException
            = Assert
                .Throws<FailException>(
                    () =>
                        Executed
                            .Run(
                                "static class Probe { public static string Run() => missing; }"));

        Assert
            .Contains(
                "CS0103",
                failException.Message);
    }

    [Fact]
    public void Names_The_Exception_A_Probe_Throws()
    {
        Assert
            .Equal(
                "threw InvalidOperationException",
                Executed
                    .Run(
                        "static class Probe { public static string Run() => throw new System.InvalidOperationException(); }"));
    }

    [Fact]
    public void Returns_What_The_Probe_Computes()
    {
        Assert
            .Equal(
                "6",
                Executed
                    .Run(
                        "static class Probe { public static string Run() => (2 * 3).ToString(); }"));
    }
}
