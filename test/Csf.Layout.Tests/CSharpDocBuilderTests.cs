using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

public class CSharpDocBuilderTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Empty_File_Produces_Empty_Output()
    {
        var doc = CSharpDocBuilder.BuildFromSource("");
        Assert.Equal("", _renderer.Render(doc));
    }

    [Fact]
    public void Single_Using_Renders_With_Hard_Line_After()
    {
        var doc = CSharpDocBuilder.BuildFromSource("using System;");
        Assert.Equal("using System;\n", _renderer.Render(doc));
    }

    [Fact]
    public void File_Scoped_Namespace_With_Empty_Class()
    {
        var source = "namespace Foo;\n\npublic class Bar { }\n";
        var doc = CSharpDocBuilder.BuildFromSource(source);
        Assert.Equal(
            "namespace Foo;\n\npublic class Bar { }\n",
            _renderer.Render(doc));
    }

    [Fact]
    public void Using_Plus_File_Scoped_Namespace_Plus_Class()
    {
        var source = """
            using System;

            namespace Foo;

            public class Bar { }

            """;
        var doc = CSharpDocBuilder.BuildFromSource(source);
        Assert.Equal(
            "using System;\n\nnamespace Foo;\n\npublic class Bar { }\n",
            _renderer.Render(doc));
    }

    [Fact]
    public void Block_Namespace_Throws_NotImplemented_In_Plan_1()
    {
        var source = "namespace Foo { public class Bar { } }";
        Assert.Throws<NotImplementedException>(() => CSharpDocBuilder.BuildFromSource(source));
    }
}
