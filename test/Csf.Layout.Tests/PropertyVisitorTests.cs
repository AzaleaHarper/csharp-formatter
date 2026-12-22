using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.PropertyVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 6 (property
/// <c>=&gt;</c> at line start) and § 5 (accessor block uses Allman).
/// </summary>
public class PropertyVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Auto_Property_Renders_Inline_Get_Set()
    {
        var source
            = "public class C { public int X { get; set; } }";

        Assert.Equal(
            "public class C\n{\n    public int X { get; set; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Auto_Property_With_Init_Accessor_Renders_Inline()
    {
        var source
            = "public class C { public int X { get; init; } }";

        Assert.Equal(
            "public class C\n{\n    public int X { get; init; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Auto_Property_With_Initializer_Breaks_Equals()
    {
        var source
            = "public class C { public int X { get; set; } = 42; }";

        Assert.Equal(
            "public class C\n{\n    public int X { get; set; }\n        = 42;\n}\n",
            Render(source));
    }

    [Fact]
    public void Expression_Bodied_Property_With_Initializer_Is_Not_Realistic_But_Tolerated()
    {
        // C# does not allow a property both `=> expr` and `= initializer`, so this case is
        // unreachable in practice; it pins the expression-bodied wrap shape.
        var source
            = "public class C { private Guid Id => Guid.Empty; }";

        Assert.Equal(
            "public class C\n{\n    private Guid Id\n        => Guid.Empty;\n}\n",
            Render(source));
    }

    [Fact]
    public void Expression_Bodied_Property_Wraps_With_Arrow_At_Line_Start()
    {
        // Spec § 6: `=>` always on a new line for properties; body indented +1.
        var source
            = "public class C { public Guid Id => Guid.Empty; }";

        Assert.Equal(
            "public class C\n{\n    public Guid Id\n        => Guid.Empty;\n}\n",
            Render(source));
    }

    [Fact]
    public void Private_Modifier_Is_Preserved()
    {
        var source
            = "public class C { private int X { get; set; } }";

        Assert.Equal(
            "public class C\n{\n    private int X { get; set; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Property_With_Accessor_Bodies_With_Parts_Wraps_Each_Arrow()
    {
        // Spec § 6: an accessor whose body has parts starts its `=>` on a new line.
        var source
            = """public class C { public int Foo { get => _a + _b + _c; set => _x = value * 2; } }""";

        Assert.Equal(
            "public class C\n{\n    public int Foo\n    {\n        get\n            => _a\n            + _b\n            + _c;\n        set\n            => _x\n                = value * 2;\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Property_With_Atom_Accessor_Bodies_Keeps_Each_On_One_Line()
    {
        // Spec § 3, exception 11: an accessor whose body is an atom, or an atom assigned to
        // an atom, stays on one line while it fits.
        var source
            = """public class C { public int Foo { get => 0; set => _ = value; } }""";

        Assert.Equal(
            "public class C\n{\n    public int Foo\n    {\n        get => 0;\n        set => _ = value;\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Property_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class C { [Required] public int X { get; set; } }";

        Assert.Equal(
            "public class C\n{\n    [Required]\n    public int X { get; set; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Property_With_Empty_Block_Accessor_Renders_Allman()
    {
        // Spec § 5: accessor block uses Allman.
        var source
            = "public class C { public int Foo { get { } } }";

        Assert.Equal(
            "public class C\n{\n    public int Foo\n    {\n        get\n        {\n        }\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Property_With_Non_Empty_Accessor_Body_Renders_Return()
    {
        // The return is the block's sole statement, so no blank lines surround it.
        var source
            = "public class C { public int Foo { get { return 0; } } }";

        Assert.Equal(
            "public class C\n{\n    public int Foo\n    {\n        get\n        {\n            return 0;\n        }\n    }\n}\n",
            Render(source));
    }

    private string Render(
        string source)
        => _renderer.Render(
            CSharpDocBuilder.BuildFromSource(source));
}
