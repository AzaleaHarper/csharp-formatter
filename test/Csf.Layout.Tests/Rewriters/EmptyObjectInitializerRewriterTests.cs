using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class EmptyObjectInitializerRewriterTests
{
    [Fact]
    public void Drops_Empty_Initializer_After_Constructor_Call()
    {
        const string input
            = """class C { void F() { var c = new Coordinate(1, 2, 3) { }; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "new Coordinate(1, 2, 3);",
                output);

        Assert
            .DoesNotContain(
                "{ }",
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

        return new EmptyObjectInitializerRewriter()
            .Visit(
                syntaxNode)
            .ToFullString();
    }

    [Fact]
    public void Drops_Empty_Initializer_After_Empty_Argument_List()
    {
        const string input
            = """class C { void F() { var c = new Coordinate() { }; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "new Coordinate();",
                output);

        Assert
            .DoesNotContain(
                "{ }",
                output);
    }

    [Fact]
    public void Drops_Empty_Initializer_After_Implicit_Constructor_Call()
    {
        const string input
            = """class C { void F() { Coordinate c = new(1, 2) { }; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "new(1, 2);",
                output);

        Assert
            .DoesNotContain(
                "{ }",
                output);
    }

    [Fact]
    public void Keeps_Empty_Initializer_When_No_Argument_List()
    {
        // `new Coordinate { }` has no `()` — dropping the braces would yield the
        // uncompilable `new Coordinate`, so the rewriter must leave it alone.
        const string input
            = """class C { void F() { var c = new Coordinate { }; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "new Coordinate { }",
                output);
    }

    [Fact]
    public void Keeps_Initializer_With_Members()
    {
        const string input
            = """class C { void F() { var c = new Coordinate(1) { X = 2 }; } }""";

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "{ X = 2 }",
                output);
    }
}
