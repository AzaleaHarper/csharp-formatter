using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for the blank-line rule between members: every pair of consecutive
/// type members is separated by exactly one blank line, in every type
/// (class, struct, record, interface), so all members "breathe". No blank
/// precedes the first member or follows the last.
/// </summary>
public class TypeVisitorBlankLineTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Field_After_Initialized_Field_Has_Blank_Line_Between()
    {
        // The initialized field "has content" → blank line below it.
        var source
            = """public class C { public static readonly int X = 42; private int _y; }""";

        Assert
            .Equal(
                "public class C\n{\n    public static readonly int X\n        = 42;\n\n    private int _y;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Bare_Field_And_Bare_Property_Are_Separated_By_A_Blank()
    {
        // Plan 4 Task 24f gap 2: a field and a property are different member kinds,
        // so a blank line separates them even when both are bare. MemberReorderRewriter
        // (Plan 3 Task 12) sorts the field first.
        var source
            = """public class C { public int P { get; set; } private int _x; }""";

        Assert
            .Equal(
                "public class C\n{\n    private int _x;\n\n    public int P { get; set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Bare_Field_Before_Method_Is_Separated_By_A_Blank_Line()
    {
        // Plan 4 Task 24f gap 2: a method is a different member kind than a field,
        // so a blank line separates them even though the field is bare.
        var source
            = "public class C { private int _x; public void M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    private int _x;\n\n    public void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Consecutive_Bodyless_Interface_Members_Are_Separated_By_A_Blank_Line()
    {
        // Plan 4 Task 24j: two bodyless interface members "breathe" — every pair of
        // consecutive interface members is separated by a blank line, the same way
        // class members and block statements already are.
        var source
            = "public interface IShape { void Draw(); void Erase(); }";

        Assert
            .Equal(
                "public interface IShape\n{\n    void Draw();\n\n    void Erase();\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Const_Field_Followed_By_Bare_Field_Has_Blank_Line_Between()
    {
        // Const fields ALWAYS have an initializer → "has content" → blank line below.
        var source
            = """public class C { public const int Max = 50; private int _x; }""";

        Assert
            .Equal(
                "public class C\n{\n    public const int Max\n        = 50;\n\n    private int _x;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Property_Followed_By_Method_Has_Blank_Line_Between()
    {
        // Expression-bodied property "has content" → blank line below. The
        // follower is a method so canonical member order keeps the property
        // first (a field would sort ahead of it).
        var source
            = "public class C { public int X => 0; void M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    public int X\n        => 0;\n\n    private void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void First_Member_Has_No_Leading_Blank_Last_Has_No_Trailing_Blank()
    {
        // The blank-line rule is purely inter-member: the first member sits
        // directly after the opening brace, the last directly before the close.
        var source
            = "public class C { private int _x; private int _y; }";

        var rendered
            = Render(
                source);

        Assert
            .StartsWith(
                "public class C\n{\n    private int _x;\n",
                rendered);

        Assert
            .EndsWith(
                "    private int _y;\n}\n",
                rendered);

        Assert
            .DoesNotContain(
                "{\n\n",
                rendered);

        Assert
            .DoesNotContain(
                "\n\n}",
                rendered);

        // Never two consecutive blank lines.
        Assert
            .DoesNotContain(
                "\n\n\n",
                rendered);
    }

    [Fact]
    public void Initialized_Auto_Property_Followed_By_Method_Has_Blank_Line_Between()
    {
        // Auto-property with initializer "has content" → blank line below. The
        // follower is a method so canonical member order keeps the property
        // first (a field would sort ahead of it).
        var source
            = """public class C { public int X { get; set; } = 42; void M() { } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int X { get; set; }\n        = 42;\n\n    private void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Sibling_Top_Level_Types_Are_Separated_By_A_Blank_Line()
    {
        // Plan 4 Task 24f gap 2: a blank line separates every sibling top-level type.
        var source
            = "namespace N; public class A { } public class B { }";

        Assert
            .Equal(
                "namespace N;\n\npublic class A { }\n\npublic class B { }\n",
                Render(
                    source));
    }

    [Fact]
    public void Three_Bare_Fields_Are_Each_Separated_By_A_Blank_Line()
    {
        var source
            = """public class C { private int _x; private int _y; private int _z; }""";

        Assert
            .Equal(
                "public class C\n{\n    private int _x;\n\n    private int _y;\n\n    private int _z;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Two_Consecutive_Bare_Auto_Properties_Are_Separated_By_A_Blank()
    {
        // Every pair of consecutive members breathes — two bare auto-properties
        // are separated by exactly one blank line.
        var source
            = """public class C { public int A { get; set; } public int B { get; set; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int A { get; set; }\n\n    public int B { get; set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Two_Consecutive_Bodyless_Fields_Are_Separated_By_A_Blank()
    {
        // Every pair of consecutive members breathes — two bodyless fields are
        // separated by exactly one blank line.
        var source
            = "public class C { private int _x; private int _y; }";

        Assert
            .Equal(
                "public class C\n{\n    private int _x;\n\n    private int _y;\n}\n",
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
