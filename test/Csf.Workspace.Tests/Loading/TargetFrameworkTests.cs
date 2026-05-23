using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class TargetFrameworkTests
{
    [Fact]
    public void BaseMoniker_Is_The_Whole_Moniker_When_There_Is_No_Suffix()
    {
        var targetFramework
            = new TargetFramework(
                "net9.0");

        Assert.Equal(
            "net9.0",
            targetFramework
                .BaseMoniker);
    }

    [Fact]
    public void BaseMoniker_Strips_The_Platform_Suffix_From_A_Rid_Qualified_Moniker()
    {
        var targetFramework
            = new TargetFramework(
                "net9.0-windows");

        Assert.Equal(
            "net9.0",
            targetFramework
                .BaseMoniker);
    }

    [Fact]
    public void NetVersion_Is_Null_For_A_Non_Net_Moniker()
    {
        var targetFramework
            = new TargetFramework(
                "netstandard2.0");

        Assert.Null(
            targetFramework
                .NetVersion);
    }

    [Fact]
    public void NetVersion_Parses_The_Base_Of_A_Rid_Qualified_Moniker()
    {
        var targetFramework
            = new TargetFramework(
                "net9.0-windows10.0.19041.0");

        Assert.Equal(
            9,
            targetFramework
                .NetVersion!
                .Major);
    }

    [Fact]
    public void NetVersion_Parses_The_Major_And_Minor_Of_A_Net_Moniker()
    {
        var targetFramework
            = new TargetFramework(
                "net9.0");

        Assert.Equal(
            9,
            targetFramework
                .NetVersion!
                .Major);

        Assert.Equal(
            0,
            targetFramework
                .NetVersion!
                .Minor);
    }
}
