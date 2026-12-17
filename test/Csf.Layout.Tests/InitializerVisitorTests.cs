using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 3: an initializer with one or more elements chops; an empty <c>{ }</c> stays inline.
/// The visitor keeps the author's trailing comma; adding one is a rewrite (spec § 12).
/// </summary>
public class InitializerVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void An_Entry_Keeps_Both_Its_Own_Comment_And_The_One_On_Its_Comma()
    {
        // `A = 1 /* x */, // y`: both comments follow the comma, the entry's own first; losing
        // either makes the round-trip check refuse the file.
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Widget { A = 1 /* x */, // y\n B = 2 }");

        Assert.Equal(
            "\n{\n    A = 1, /* x */ // y\n    B = 2\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Collection_Initializer_Chops()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new List<int> { 1, 2, 3 }""");

        Assert.Equal(
            "\n{\n    1,\n    2,\n    3\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Empty_Initializer_Renders_Inline_Braces()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Point { }");

        Assert.Equal(
            " { }",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Nested_Initializer_Indents_Inside_Outer()
    {
        // The inner brace aligns with the element line it sits on, its elements one level deeper.
        // The trailing comma stays as authored.
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Outer { Inner = new Inner { X = 1 } }""");

        Assert.Equal(
            "\n{\n    Inner\n        = new Inner\n        {\n            X = 1\n        }\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Object_Initializer_With_Author_Trailing_Comma_Preserved()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Point { X = 1, Y = 2, }""");

        Assert.Equal(
            "\n{\n    X = 1,\n    Y = 2,\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Object_Initializer_Without_Trailing_Comma_Preserved()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Point { X = 1, Y = 2 }""");

        Assert.Equal(
            "\n{\n    X = 1,\n    Y = 2\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Single_Element_Initializer_Still_Chops()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Point { X = 1 }");

        Assert.Equal(
            "\n{\n    X = 1\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    [Fact]
    public void Two_Comments_On_One_Comma_Both_Render()
    {
        // The shape the first pass makes of `A = 1 /* x */, // y`; the second pass must keep
        // both, or the fixed point is never reached and the file is refused.
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Widget { A = 1, /* x */ // y\n B = 2 }");

        Assert.Equal(
            "\n{\n    A = 1, /* x */ // y\n    B = 2\n}",
            _renderer
                .Render(
                    InitializerVisitor.Build(
                        initializerExpressionSyntax)));
    }

    private static InitializerExpressionSyntax ParseInitializer(
        string source)
    {
        var objectCreationExpressionSyntax
            = (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        return objectCreationExpressionSyntax.Initializer!;
    }
}
