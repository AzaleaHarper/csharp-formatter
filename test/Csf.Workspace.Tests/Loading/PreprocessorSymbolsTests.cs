using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class PreprocessorSymbolsTests
{
    [Fact]
    public void For_A_Non_Net_Moniker_Yields_Only_The_DefineConstants()
    {
        var symbols
            = PreprocessorSymbols
                .For(
                    defineConstants: [
                        "DEBUG"
                    ],
                    targetFramework: new TargetFramework(
                        "netstandard2.0"));

        Assert
            .Equal(
                [
                    "DEBUG"
                ],
                symbols);
    }

    [Fact]
    public void For_Appends_The_Projects_DefineConstants()
    {
        var symbols
            = PreprocessorSymbols
                .For(
                    defineConstants: [
                        "DEBUG",
                        "TRACE"
                    ],
                    targetFramework: new TargetFramework(
                        "net9.0"));

        Assert
            .Contains(
                "DEBUG",
                symbols);

        Assert
            .Contains(
                "TRACE",
                symbols);
    }

    [Fact]
    public void For_Net9_Includes_The_Exact_Symbol_And_The_OrGreater_Chain()
    {
        var symbols
            = PreprocessorSymbols
                .For(
                    defineConstants: [],
                    targetFramework: new TargetFramework(
                        "net9.0"));

        Assert
            .Contains(
                "NET",
                symbols);

        Assert
            .Contains(
                "NET9_0",
                symbols);

        Assert
            .Contains(
                "NET9_0_OR_GREATER",
                symbols);

        Assert
            .Contains(
                "NET6_0_OR_GREATER",
                symbols);

        Assert
            .Contains(
                "NETCOREAPP",
                symbols);
    }
}
