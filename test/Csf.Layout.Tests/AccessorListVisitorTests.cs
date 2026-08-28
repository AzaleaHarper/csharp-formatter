using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.AccessorListVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Targets the auto-property inline
/// vs. multi-line distinction and the per-accessor body shapes (expression body,
/// empty block body) from spec § 4.6 and § 4.10.
/// </summary>
public class AccessorListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Accessor_Attribute_Renders_On_Own_Line_Above_Keyword()
    {
        // Plan 4 Task 24e rule 5: an accessor-level attribute renders on the line
        // ABOVE the accessor keyword (like a member attribute), not inline.
        var source
            = """
            public class C
            {
                public int X
                {
                    [System.Obsolete]
                    get => 0;
                }
            }
            """;

        Assert
            .Contains(
                "[System.Obsolete]\n        get",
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
    public void Auto_Property_Modifiers_On_Set_Accessor_Are_Preserved()
    {
        // `private set` on an otherwise-auto property is preserved inside the auto-style
        // brace pair. RoundTripCheck would otherwise reject the formatter output.
        var source
            = "public class C { public int X { get; private set; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; private set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Empty_Block_Accessor_Multiplied_Renders_Allman_For_Each()
    {
        var source
            = "public class C { public int X { get { } set { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X\n    {\n        get\n        {\n        }\n        set\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Get_Only_Auto_Property_Renders_Inline()
    {
        var source
            = "public class C { public int X { get; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Mixed_Auto_And_Expression_Body_Forces_Multi_Line()
    {
        // One accessor expression-bodied → not auto-property; multi-line shape applies.
        // The bare `set` becomes `set;` on its own line at the +1 indent.
        var source
            = "public class C { public int X { get => 0; set; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X\n    {\n        get\n            => 0;\n        set;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Non_Empty_Accessor_Block_Renders_Through_BlockVisitor()
    {
        // Phase C / Task 11: setter with one expression statement renders the body
        // through BlockVisitor at +1 from the accessor's brace level.
        var source
            = "public class C { public int X { set { _ = value; } } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X\n    {\n        set\n        {\n            _\n                = value;\n        }\n    }\n}\n",
                Render(
                    source));
    }
}
