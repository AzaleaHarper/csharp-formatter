using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class SplitVariableDeclarationRewriterTests
{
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

        while ((index = haystack.IndexOf(needle, index, System.StringComparison.Ordinal)) >= 0)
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
}
