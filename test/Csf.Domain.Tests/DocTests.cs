using Xunit;

namespace Csf.Domain.Tests;

public class DocTests
{
    [Fact]
    public void DocConcat_Holds_Items()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocText(
                        "b")
                ]);

        Assert
            .Equal(
                2,
                docConcat
                    .Items
                    .Count);
    }

    [Fact]
    public void DocEmpty_Is_Singleton()
    {
        Assert
            .Same(
                DocEmpty.Instance,
                DocEmpty.Instance);
    }

    [Fact]
    public void DocGroup_Default_Not_Forced_To_Break()
    {
        DocGroup docGroup
            = new(
                new DocText(
                    "x"));

        Assert
            .False(
                docGroup
                    .ShouldBreak);
    }

    [Fact]
    public void DocIndent_Carries_Levels()
    {
        DocIndent docIndent
            = new(
                2,
                new DocText(
                    "x"));

        Assert
            .Equal(
                2,
                docIndent
                    .Levels);
    }

    [Fact]
    public void DocLine_Default_Soft()
    {
        DocLine docLine
            = new(
                LineMode.Soft);

        Assert
            .Equal(
                LineMode.Soft,
                docLine
                    .Mode);
    }

    [Fact]
    public void DocText_Holds_Value()
    {
        DocText docText
            = new(
                "hello");

        Assert
            .Equal(
                "hello",
                docText
                    .Value);
    }

    [Fact]
    public void SpecConstants_Match_Spec()
    {
        Assert
            .Equal(
                80,
                SpecConstants.MaxLineLength);

        Assert
            .Equal(
                4,
                SpecConstants.IndentWidthCSharp);

        Assert
            .Equal(
                2,
                SpecConstants.IndentWidthRazor);
    }
}
