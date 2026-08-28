using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.PropertyVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.6 (property
/// <c>=&gt;</c> at line start) and § 4.10 (accessor block uses Allman).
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

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; set; }\n}\n",
                Render(
                    source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Fact]
    public void Auto_Property_With_Init_Accessor_Renders_Inline()
    {
        var source
            = "public class C { public int X { get; init; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; init; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Auto_Property_With_Initializer_Breaks_Equals()
    {
        var source
            = "public class C { public int X { get; set; } = 42; }";

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; set; }\n        = 42;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Property_With_Initializer_Is_Not_Realistic_But_Tolerated()
    {
        // C# does not allow a property to have BOTH `=> expr` AND `= initializer`,
        // so this case is unreachable in practice; this test pins the more common
        // expression-bodied wrap shape against any future regression.
        var source
            = "public class C { private Guid Id => Guid.Empty; }";

        Assert
            .Equal(
                "public class C\n{\n    private Guid Id\n        => Guid.Empty;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Property_Wraps_With_Arrow_At_Line_Start()
    {
        // Spec § 4.6: `=>` always on a new line for properties; body indented +1.
        var source
            = "public class C { public Guid Id => Guid.Empty; }";

        Assert
            .Equal(
                "public class C\n{\n    public Guid Id\n        => Guid.Empty;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Private_Modifier_Is_Preserved()
    {
        var source
            = "public class C { private int X { get; set; } }";

        Assert
            .Equal(
                "public class C\n{\n    private int X { get; set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Property_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class C { [Required] public int X { get; set; } }";

        Assert
            .Equal(
                "public class C\n{\n    [Required]\n    public int X { get; set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Property_With_Empty_Block_Accessor_Renders_Allman()
    {
        // Spec § 4.10: accessor block uses Allman.
        var source
            = "public class C { public int Foo { get { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public int Foo\n    {\n        get\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Property_With_Expression_Bodied_Accessors_Wraps_Each_Arrow()
    {
        // Spec § 4.6: accessor `=>` always wraps before `=>`.
        var source
            = """public class C { public int Foo { get => 0; set => _ = value; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int Foo\n    {\n        get\n            => 0;\n        set\n            => _ = value;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Property_With_Non_Empty_Accessor_Body_Renders_Return()
    {
        // Phase C / Task 11: getter with a return statement renders through
        // BlockVisitor; the return is not surrounded by blank lines because it is the
        // sole statement in the block.
        var source
            = "public class C { public int Foo { get { return 0; } } }";

        Assert
            .Equal(
                "public class C\n{\n    public int Foo\n    {\n        get\n        {\n            return 0;\n        }\n    }\n}\n",
                Render(
                    source));
    }
}
