using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for the blank-line rule between members per spec § 4.8: a blank line
/// follows any member that "has content" (initializer, body statements, or
/// expression body); bare members (uninitialized fields, empty methods, bare
/// properties) stack with no blank between them. The full normalizer is
/// Phase G / Task 23 — this set pins the partial implementation that Task 8
/// requires.
/// </summary>
public class TypeVisitorBlankLineTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Bare_Field_After_Initialized_Field_Has_Blank_Line_Between()
    {
        // The initialized field "has content" → blank line below it.
        var source = "public class C { public static readonly int X = 42; private int _y; }";
        Assert.Equal(
            "public class C\n{\n    public static readonly int X\n        = 42;\n\n    private int _y;\n}\n",
            Render(source));
    }

    [Fact]
    public void Bare_Field_And_Bare_Property_Stack_Without_Blank()
    {
        // Auto-property without initializer = no content → no blank between bare
        // members. MemberReorderRewriter (Plan 3 Task 12) sorts the field first.
        var source = "public class C { public int P { get; set; } private int _x; }";
        Assert.Equal(
            "public class C\n{\n    private int _x;\n    public int P { get; set; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Bare_Properties_Stack_Without_Blank_Line()
    {
        var source = "public class C { public int A { get; set; } public int B { get; set; } }";
        Assert.Equal(
            "public class C\n{\n    public int A { get; set; }\n    public int B { get; set; }\n}\n",
            Render(source));
    }

    [Fact]
    public void Const_Field_Followed_By_Bare_Field_Has_Blank_Line_Between()
    {
        // Const fields ALWAYS have an initializer → "has content" → blank line below.
        var source = "public class C { public const int Max = 50; private int _x; }";
        Assert.Equal(
            "public class C\n{\n    public const int Max\n        = 50;\n\n    private int _x;\n}\n",
            Render(source));
    }

    [Fact]
    public void Expression_Bodied_Property_Followed_By_Method_Has_Blank_Line_Between()
    {
        // Expression-bodied property "has content" → blank line below. The
        // follower is a method so canonical member order keeps the property
        // first (a field would sort ahead of it).
        var source = "public class C { public int X => 0; void M() { } }";
        Assert.Equal(
            "public class C\n{\n    public int X\n        => 0;\n\n    private void M()\n    {\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Initialized_Auto_Property_Followed_By_Method_Has_Blank_Line_Between()
    {
        // Auto-property with initializer "has content" → blank line below. The
        // follower is a method so canonical member order keeps the property
        // first (a field would sort ahead of it).
        var source = "public class C { public int X { get; set; } = 42; void M() { } }";
        Assert.Equal(
            "public class C\n{\n    public int X { get; set; } = 42;\n\n    private void M()\n    {\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Three_Bare_Fields_Stack_Without_Blank_Lines()
    {
        var source = "public class C { private int _x; private int _y; private int _z; }";
        Assert.Equal(
            "public class C\n{\n    private int _x;\n    private int _y;\n    private int _z;\n}\n",
            Render(source));
    }

    private string Render(string source)
        => _renderer.Render(CSharpDocBuilder.BuildFromSource(source));
}
