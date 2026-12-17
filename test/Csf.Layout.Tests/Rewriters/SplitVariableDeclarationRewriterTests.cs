using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class SplitVariableDeclarationRewriterTests
{
    [Fact]
    public void Keeps_Doc_Comment_And_Attribute_Comment_On_The_First_Field_Only()
    {
        var output
            = Rewrite(
                "class C {\n/// <summary>Sizes.</summary>\n[A] // old\nprivate int /* t */ _w = 1, // in pixels\n_h = 2;\n}");

        foreach (var comment in new[]
            {
                "/// <summary>Sizes.</summary>",
                "// old",
                "/* t */",
                "// in pixels",
            })
        {
            Assert
                .Equal(
                    1,
                    Occurrences(
                        output,
                        comment));
        }

        Assert
            .Equal(
                2,
                Occurrences(
                    output,
                    "[A]"));
    }

    [Fact]
    public void Keeps_Every_Comment_Once_When_Splitting_A_Local()
    {
        var output
            = Rewrite(
                "class C { void F() {\n// above\nint a = 1, /* mid */ b = 2; // after\nint c = 3, // c note\n    // about d\n    d = 4; // d note\n} }");

        foreach (var comment in new[]
            {
                "// above",
                "/* mid */",
                "// after",
                "// c note",
                "// about d",
                "// d note",
            })
        {
            Assert
                .Equal(
                    1,
                    Occurrences(
                        output,
                        comment));
        }

        // Each comment stays with its own variable, in order.
        Assert
            .Matches(
                @"// above\s+int a = 1;\s+/\* mid \*/ int b = 2; // after\s+int c = 3; // c note\s+// about d\s+int d = 4; // d note",
                output);
    }

    private static int Occurrences(
        string text,
        string value)
        => (text.Length - text.Replace(value, "").Length) / value.Length;

    [Fact]
    public void Keeps_Initializers_With_Their_Own_Variable()
    {
        const string input
            = "class C { void F() { int x = 10, y, z = 30; } }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "int x = 10;",
                output);

        Assert
            .Contains(
                "int y;",
                output);

        Assert
            .Contains(
                "int z = 30;",
                output);
    }

    [Fact]
    public void Leaves_Single_Variable_Field_Declaration_Unchanged()
    {
        const string input
            = "class C { private int _x; }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "private int _x;",
                output);
    }

    [Fact]
    public void Leaves_Single_Variable_Local_Declaration_Unchanged()
    {
        const string input
            = "class C { void F() { int a = 1; } }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "int a = 1;",
                output);

        Assert
            .DoesNotContain(
                ",",
                output);
    }

    [Fact]
    public void Preserves_Attributes_On_Each_Split_Field()
    {
        const string input
            = "class C { [Obsolete] private int _x, _y; }";

        var output
            = Rewrite(
                input);

        // Each split field keeps its own [Obsolete] attribute list.
        Assert
            .Equal(
                2,
                CountOccurrences(
                    output,
                    "[Obsolete]"));

        Assert
            .Contains(
                "private int _x;",
                output);

        Assert
            .Contains(
                "private int _y;",
                output);
    }

    private static int CountOccurrences(
        string haystack,
        string needle)
    {
        var count
            = 0;

        var index
            = 0;

        while ((index
            = haystack
                .IndexOf(
                    needle,
                    index,
                    System
                        .StringComparison
                        .Ordinal))
            >= 0)
        {
            count++;

            index
                += needle
                    .Length;
        }

        return count;
    }

    [Fact]
    public void Preserves_Modifiers_On_Each_Split_Field()
    {
        const string input
            = """class C { private static readonly int _a = 1, _b = 2; }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "private static readonly int _a = 1;",
                output);

        Assert
            .Contains(
                "private static readonly int _b = 2;",
                output);
    }

    [Fact]
    public void Preserves_Modifiers_On_Each_Split_Local()
    {
        const string input
            = "class C { void F() { const int a = 1, b = 2; } }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "const int a = 1;",
                output);

        Assert
            .Contains(
                "const int b = 2;",
                output);
    }

    [Fact]
    public void Splits_Local_Declaration_Inside_Switch_Section()
    {
        const string input
            = """class C { void F(int n) { switch (n) { case 1: int a = 1, b = 2; break; } } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "int a = 1;",
                output);

        Assert
            .Contains(
                "int b = 2;",
                output);
    }

    [Fact]
    public void Splits_Multi_Variable_Event_Field_Declaration()
    {
        const string input
            = "class C { public event System.Action A, B; }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "public event System.Action A;",
                output);

        Assert
            .Contains(
                "public event System.Action B;",
                output);
    }

    [Fact]
    public void Splits_Multi_Variable_Field_Declaration()
    {
        const string input
            = "class C { private int _x, _y, _z; }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "private int _x;",
                output);

        Assert
            .Contains(
                "private int _y;",
                output);

        Assert
            .Contains(
                "private int _z;",
                output);

        Assert
            .DoesNotContain(
                ",",
                output);
    }

    [Fact]
    public void Splits_Multi_Variable_Field_Declaration_In_Union()
    {
        // A union's fields split exactly as a class's do.
        var output
            = Rewrite(
                "union Pet(Dog, Cat) { static int a, b; }");

        Assert
            .Contains(
                "static int a;",
                output);

        Assert
            .Contains(
                "static int b;",
                output);

        Assert
            .Equal(
                Rewrite(
                    "class Pet { static int a, b; }")
                    .Replace(
                        "class Pet",
                        "union Pet(Dog, Cat)"),
                output);
    }

    [Fact]
    public void Splits_Multi_Variable_Field_With_Initializers()
    {
        const string input
            = "class C { private int _a = 1, _b = 2; }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "private int _a = 1;",
                output);

        Assert
            .Contains(
                "private int _b = 2;",
                output);
    }

    [Fact]
    public void Splits_Multi_Variable_Local_Declaration()
    {
        const string input
            = "class C { void F() { int a = 1, b = 2, c = 3; } }";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "int a = 1;",
                output);

        Assert
            .Contains(
                "int b = 2;",
                output);

        Assert
            .Contains(
                "int c = 3;",
                output);

        Assert
            .DoesNotContain(
                ",",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxNode
            = CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        return new SplitVariableDeclarationRewriter()
            .Visit(
                syntaxNode)
            .ToFullString();
    }
}
