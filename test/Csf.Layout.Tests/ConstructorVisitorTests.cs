using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.ConstructorVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>: the parameter list chops (spec § 3), an
/// initializer sits on its own line one level in (§ 5), an expression body keeps its form (§ 6).
/// </summary>
public class ConstructorVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Ctor_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class Foo { [Test] public Foo() { } }";

        Assert.Equal(
            "public class Foo\n{\n    [Test]\n    public Foo() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Ctor_With_Base_Initializer_Renders_On_Own_Indented_Line()
    {
        // The initializer's argument list chops one argument per line like any other (spec § 3).
        var source
            = """public class Foo : Bar { public Foo(int x) : base(x) { } }""";

        Assert.Equal(
            "public class Foo\n    : Bar\n{\n    public Foo(\n        int x)\n        : base(\n            x) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Ctor_With_Parameters_Chops_The_Param_List()
    {
        var source
            = "public class Foo { public Foo(int x, int y) { } }";

        Assert.Equal(
            "public class Foo\n{\n    public Foo(\n        int x,\n        int y) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Ctor_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        var source
            = "public class Foo { public Foo() { var x = 1; } }";

        Assert.Equal(
            "public class Foo\n{\n    public Foo()\n    {\n        var x\n            = 1;\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Ctor_With_This_Initializer_Renders_On_Own_Indented_Line()
    {
        // An empty initializer argument list stays inline. Member reorder orders constructors by
        // ascending arity, so the parameterless one renders first.
        var source
            = """public class Foo { public Foo(int x) : this() { } public Foo() { } }""";

        Assert.Equal(
            "public class Foo\n{\n    public Foo() { }\n\n    public Foo(\n        int x)\n        : this() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Empty_Parameterless_Ctor_Renders_Inline_Header_With_Allman_Body()
    {
        var source
            = "public class Foo { public Foo() { } }";

        Assert.Equal(
            "public class Foo\n{\n    public Foo() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Expression_Bodied_Ctor_Renders_Verbatim()
    {
        // A constructor keeps the body form it was written in (spec § 6).
        var source
            = """public class Foo { private int _x; public Foo(int x) => _x = x; }""";

        Assert.Equal(
            "public class Foo\n{\n    private int _x;\n\n    public Foo(\n        int x)\n        => _x = x;\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
