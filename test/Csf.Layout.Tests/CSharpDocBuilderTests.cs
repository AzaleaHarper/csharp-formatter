using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

public class CSharpDocBuilderTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Block_Namespace_Is_Rewritten_To_File_Scoped()
    {
        // Plan 2 / Task 22 added block-scoped namespace support; Plan 3 Task 5's
        // FileScopedNamespaceRewriter rewrites a sole block-scoped namespace to
        // file-scoped form per spec § 4.6.
        var source = "namespace Foo { public class Bar { } }";

        Assert.Equal(
            "namespace Foo;\n\npublic class Bar { }\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                    source)));
    }

    [Fact]
    public void Delegate_Inside_File_Scoped_Namespace()
    {
        var source = "namespace Foo;\n\npublic delegate void D();\n";

        Assert.Equal(
            "namespace Foo;\n\npublic delegate void D();\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                    source)));
    }

    [Fact]
    public void Empty_File_Produces_Empty_Output()
    {
        var doc = CSharpDocBuilder.BuildFromSource(
            "");

        Assert.Equal(
            "",
            _renderer
                .Render(
                    doc));
    }

    [Fact]
    public void Enum_Inside_File_Scoped_Namespace()
    {
        var source = "namespace Foo;\n\npublic enum Color { Red, }\n";

        Assert.Equal(
            "namespace Foo;\n\npublic enum Color\n{\n    Red,\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                    source)));
    }

    [Fact]
    public void File_Scoped_Namespace_With_Empty_Class()
    {
        var source = "namespace Foo;\n\npublic class Bar { }\n";

        var doc = CSharpDocBuilder.BuildFromSource(
            source);

        Assert.Equal(
            "namespace Foo;\n\npublic class Bar { }\n",
            _renderer
                .Render(
                    doc));
    }

    [Fact]
    public void Single_Using_Renders_With_Hard_Line_After()
    {
        var doc = CSharpDocBuilder.BuildFromSource(
            "using System;");

        Assert.Equal(
            "using System;\n",
            _renderer
                .Render(
                    doc));
    }

    [Fact]
    public void Top_Level_Delegate_Dispatches_Through_Builder()
    {
        var source = "public delegate void D();";

        Assert.Equal(
            "public delegate void D();\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                    source)));
    }

    [Fact]
    public void Top_Level_Enum_Dispatches_Through_Builder()
    {
        var source = "public enum Color { Red, }";

        Assert.Equal(
            "public enum Color\n{\n    Red,\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                    source)));
    }

    [Fact]
    public void Using_Plus_File_Scoped_Namespace_Plus_Class()
    {
        var source = """
            using System;

            namespace Foo;

            public class Bar { }

            """;

        var doc = CSharpDocBuilder.BuildFromSource(
            source);

        Assert.Equal(
            "using System;\n\nnamespace Foo;\n\npublic class Bar { }\n",
            _renderer
                .Render(
                    doc));
    }
}
