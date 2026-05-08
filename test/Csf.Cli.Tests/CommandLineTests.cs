using Xunit;

namespace Csf.Cli.Tests;

public class CommandLineTests
{
    [Fact]
    public void Empty_Args_Is_Default_Options()
    {
        var opts = CommandLineOptions.Parse([]);
        Assert.False(opts.CheckOnly);
        Assert.False(opts.ShowHelp);
        Assert.False(opts.ShowVersion);
        Assert.Empty(opts.Paths);
    }

    [Theory]
    [InlineData("--check")]
    [InlineData("-c")]
    public void Check_Flag_Recognized(string flag)
    {
        var opts = CommandLineOptions.Parse([flag]);
        Assert.True(opts.CheckOnly);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    public void Help_Flag_Recognized(string flag)
    {
        var opts = CommandLineOptions.Parse([flag]);
        Assert.True(opts.ShowHelp);
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-V")]
    public void Version_Flag_Recognized(string flag)
    {
        var opts = CommandLineOptions.Parse([flag]);
        Assert.True(opts.ShowVersion);
    }

    [Fact]
    public void Paths_Collected_In_Order()
    {
        var opts = CommandLineOptions.Parse(["a.cs", "b.cs", "src/"]);
        Assert.Equal(["a.cs", "b.cs", "src/"], opts.Paths);
    }

    [Fact]
    public void Mixed_Args_And_Flags()
    {
        var opts = CommandLineOptions.Parse(["a.cs", "--check", "b.cs"]);
        Assert.True(opts.CheckOnly);
        Assert.Equal(["a.cs", "b.cs"], opts.Paths);
    }

    [Fact]
    public void Unknown_Flag_Throws()
    {
        Assert.Throws<ArgumentException>(() => CommandLineOptions.Parse(["--bogus"]));
    }
}
