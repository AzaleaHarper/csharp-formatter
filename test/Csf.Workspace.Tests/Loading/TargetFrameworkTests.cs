using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class TargetFrameworkTests
{
    [Fact]
    public void BaseMoniker_Is_The_Whole_Moniker_When_There_Is_No_Suffix()
    {
        TargetFramework targetFramework
            = new(
                "net9.0");

        Assert
            .Equal(
                "net9.0",
                targetFramework
                    .BaseMoniker);
    }

    [Fact]
    public void BaseMoniker_Strips_The_Platform_Suffix_From_A_Rid_Qualified_Moniker()
    {
        TargetFramework targetFramework
            = new(
                "net9.0-windows");

        Assert
            .Equal(
                "net9.0",
                targetFramework
                    .BaseMoniker);
    }

    [Theory]
    [InlineData("net9.0")]
    [InlineData("net48")]
    [InlineData("net99.9")]
    public void NetStandardVersion_Is_Null_For_A_Non_NetStandard_Moniker(
        string moniker)
        => Assert
            .Null(
                new TargetFramework(
                    moniker)
                    .NetStandardVersion);

    [Theory]
    [InlineData(
        "netstandard2.0",
        2,
        0)]
    [InlineData(
        "netstandard2.1",
        2,
        1)]
    public void NetStandardVersion_Parses_A_NetStandard_Moniker(
        string moniker,
        int major,
        int minor)
    {
        TargetFramework targetFramework
            = new(
                moniker);

        Assert
            .Equal(
                new Version(
                    major,
                    minor),
                targetFramework
                    .NetStandardVersion);
    }

    // #240 invariant: net48 must parse to null (rank last), NOT version 48. The NetVersion
    // regex requires a dot (net{N}.{M}); a tweak that accepted the dot-less legacy moniker
    // would mis-sort net48 ABOVE net9.0 and bind the under-resolved TFM at Compilations[0].
    [Fact]
    public void NetVersion_Is_Null_For_A_Legacy_Framework_Moniker()
    {
        TargetFramework targetFramework
            = new(
                "net48");

        Assert
            .Null(
                targetFramework
                    .NetVersion);
    }

    [Fact]
    public void NetVersion_Is_Null_For_A_Non_Net_Moniker()
    {
        TargetFramework targetFramework
            = new(
                "netstandard2.0");

        Assert
            .Null(
                targetFramework
                    .NetVersion);
    }

    // The DESCENDING NetVersion sort that puts the newest TFM at Compilations[0] (#240) relies
    // on a two-digit major parsing AND comparing above a single-digit one: net10.0 > net9.0
    // (Version compares numerically, not lexically — where "net10.0" < "net9.0").
    [Fact]
    public void NetVersion_Of_A_Two_Digit_Major_Parses_And_Sorts_Above_A_Single_Digit_Major()
    {
        TargetFramework netNineFramework
            = new(
                "net9.0");

        TargetFramework netTenFramework
            = new(
                "net10.0");

        Assert
            .Equal(
                new Version(
                    10,
                    0),
                netTenFramework
                    .NetVersion);

        Assert
            .True(
                netTenFramework.NetVersion > netNineFramework.NetVersion);
    }

    [Fact]
    public void NetVersion_Parses_The_Base_Of_A_Rid_Qualified_Moniker()
    {
        TargetFramework targetFramework
            = new(
                "net9.0-windows10.0.19041.0");

        Assert
            .Equal(
                9,
                targetFramework
                    .NetVersion!
                    .Major);
    }

    [Fact]
    public void NetVersion_Parses_The_Major_And_Minor_Of_A_Net_Moniker()
    {
        TargetFramework targetFramework
            = new(
                "net9.0");

        Assert
            .Equal(
                9,
                targetFramework
                    .NetVersion!
                    .Major);

        Assert
            .Equal(
                0,
                targetFramework
                    .NetVersion
                    .Minor);
    }
}
