using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.EnumVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 5 (Allman braces),
/// § 6 (one enum member per line; trailing comma on every list).
/// </summary>
public class EnumVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    // Flat-island parity (2026-12-13): a member value too long for its line goes after `=` on
    // the next line, laid out as an initialized declaration's value is.
    [Fact]
    public void A_Long_Member_Value_Goes_Below_Its_Name_And_Chops()
        => Assert
            .Equal(
                "public enum Methods\n{\n    SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering\n        = Sprinkle\n            | DripEmitters\n            | SubsurfaceSoaking\n            | FloodFurrows\n            | HandWatering,\n    [Description(\"A long flags member with an attribute\")]\n    SprinkleSubsurfaceSoakingFloodFurrows\n        = Sprinkle\n            | SubsurfaceSoaking\n            | FloodFurrows,\n}\n",
                Render(
                    """public enum Methods { SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering = Sprinkle | DripEmitters | SubsurfaceSoaking | FloodFurrows | HandWatering, [Description("A long flags member with an attribute")] SprinkleSubsurfaceSoakingFloodFurrows = Sprinkle | SubsurfaceSoaking | FloodFurrows, }"""));

    [Theory]
    [InlineData(
        "a member value with a comment inside keeps its one line",
        "public enum Methods { SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering = Sprinkle | DripEmitters /* the lot */ | SubsurfaceSoaking | FloodFurrows, }",
        "public enum Methods\n{\n    SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering = Sprinkle | DripEmitters /* the lot */ | SubsurfaceSoaking | FloodFurrows,\n}\n")]
    [InlineData(
        "a member with a comment before its = keeps its one line",
        "public enum Methods { SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering /* all */ = Sprinkle | DripEmitters | SubsurfaceSoaking | FloodFurrows, }",
        "public enum Methods\n{\n    SprinkleDripEmittersSubsurfaceSoakingFloodFurrowsHandWatering /* all */ = Sprinkle | DripEmitters | SubsurfaceSoaking | FloodFurrows,\n}\n")]
    public void A_Member_Value_Keeps_Its_Line_Where_It_Did(
        string because,
        string source,
        string expected)
        => Assert
            .True(
                expected == Render(source),
                because);

    [Fact]
    public void A_Member_Value_With_Parts_Splits_At_Its_Equals()
        => Assert
            .Equal(
                "public enum E\n{\n    R = 1,\n    W = 2,\n    X = 4,\n    RWX\n        = R\n            | W\n            | X,\n}\n",
                Render(
                    "public enum E { R = 1, W = 2, X = 4, RWX = R | W | X, }"));

    [Fact]
    public void Empty_Enum_Renders_Inline_Braces()
    {
        var source
            = "public enum Color { }";

        Assert
            .Equal(
                "public enum Color { }\n",
                Render(
                    source));
    }

    [Fact]
    public void Enum_Member_With_Explicit_Value_Preserves_Equals_Initializer()
    {
        var source
            = "public enum Status { Idle = 0, Running = 1, }";

        Assert
            .Equal(
                "public enum Status\n{\n    Idle = 0,\n    Running = 1,\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Enum_Members_Render_One_Per_Line_With_Trailing_Comma()
    {
        // Spec § 6: one enum member per line; trailing comma even on the last member.
        var source
            = "public enum Color { Red, Green, Blue }";

        Assert
            .Equal(
                "public enum Color\n{\n    Red,\n    Green,\n    Blue,\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Enum_With_Author_Trailing_Comma_Preserves_Same_Output()
    {
        var source
            = "public enum Color { Red, Green, Blue, }";

        Assert
            .Equal(
                "public enum Color\n{\n    Red,\n    Green,\n    Blue,\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Enum_With_Base_Type_Renders_Colon_Separator()
    {
        var source
            = "public enum Flags : uint { None = 0, A = 1, }";

        Assert
            .Equal(
                "public enum Flags : uint\n{\n    None = 0,\n    A = 1,\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Enum_With_Member_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public enum Status { [Obsolete] Idle, Running, }";

        Assert
            .Equal(
                "public enum Status\n{\n    [Obsolete]\n    Idle,\n    Running,\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Modifiers_Are_Preserved_In_Author_Order()
    {
        // Plan 3 / Task 20 normalizes; Plan 2 preserves what the author wrote.
        var source
            = "public unsafe enum X { A, }";

        Assert
            .Equal(
                "public unsafe enum X\n{\n    A,\n}\n",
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
}
