using Csf.Domain;
using Xunit;

namespace Csf.Domain.Tests;

public class DocTests
{
    [Fact]
    public void DocText_Holds_Value()
    {
        var doc = new DocText("hello");
        Assert.Equal("hello", doc.Value);
    }

    [Fact]
    public void DocLine_Default_Soft()
    {
        var doc = new DocLine(LineMode.Soft);
        Assert.Equal(LineMode.Soft, doc.Mode);
    }

    [Fact]
    public void DocGroup_Default_Not_Forced_To_Break()
    {
        var doc = new DocGroup(new DocText("x"));
        Assert.False(doc.ShouldBreak);
    }

    [Fact]
    public void DocIndent_Carries_Levels()
    {
        var doc = new DocIndent(2, new DocText("x"));
        Assert.Equal(2, doc.Levels);
    }

    [Fact]
    public void DocConcat_Holds_Items()
    {
        var doc = new DocConcat([new DocText("a"), new DocText("b")]);
        Assert.Equal(2, doc.Items.Count);
    }

    [Fact]
    public void DocEmpty_Is_Singleton()
    {
        Assert.Same(DocEmpty.Instance, DocEmpty.Instance);
    }

    [Fact]
    public void SpecConstants_Match_Spec()
    {
        Assert.Equal(80, SpecConstants.MaxLineLength);
        Assert.Equal(4, SpecConstants.IndentWidthCSharp);
        Assert.Equal(2, SpecConstants.IndentWidthRazor);
    }
}
