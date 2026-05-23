using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.FieldVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Covers <c>FieldDeclarationSyntax</c>
/// and <c>EventFieldDeclarationSyntax</c> (spec § 4.6 — modifier order preserved in
/// Plan 2). The blank-line rule from spec § 4.8 is exercised in
/// <see cref="TypeVisitorBlankLineTests"/>.
/// </summary>
public class FieldVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Private_Field_Renders_Single_Line()
    {
        var source
            = "public class C { private int _x; }";

        Assert.Equal(
            "public class C\n{\n    private int _x;\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));

    [Fact]
    public void Const_Field_Initializer_Breaks_Equals()
    {
        // A field initializer's `=` always breaks onto its own continuation line.
        var source
            = "public class C { public const int Max = 50; }";

        Assert.Equal(
            "public class C\n{\n    public const int Max\n        = 50;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Event_Field_With_Attribute_Renders_Attribute_Above()
    {
        var source
            = """public class C { [Obsolete] public event System.EventHandler? Click; }""";

        Assert.Equal(
            "public class C\n{\n    [Obsolete]\n    public event System.EventHandler? Click;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Event_Field_With_EventHandler_Renders_With_Event_Keyword()
    {
        var source
            = """public class C { public event System.EventHandler? Click; }""";

        Assert.Equal(
            "public class C\n{\n    public event System.EventHandler? Click;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Field_With_Attribute_Renders_Attribute_Above()
    {
        var source
            = "public class C { [Obsolete] private int _x; }";

        Assert.Equal(
            "public class C\n{\n    [Obsolete]\n    private int _x;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Multiple_Variable_Declarators_Are_Split_In_Author_Order()
    {
        // Plan 4 / Task 24d: SplitVariableDeclarationRewriter splits a multi-variable
        // field declaration into one field per variable, preserving source order.
        var source
            = "public class C { private int _x, _y, _z; }";

        Assert.Equal(
            "public class C\n{\n    private int _x;\n\n    private int _y;\n\n    private int _z;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Readonly_Static_Field_Initializer_Breaks_Equals()
    {
        // A field initializer's `=` always breaks onto its own continuation line.
        var source
            = "public class C { public static readonly int X = 42; }";

        Assert.Equal(
            "public class C\n{\n    public static readonly int X\n        = 42;\n}\n",
            Render(
                source));
    }
}
