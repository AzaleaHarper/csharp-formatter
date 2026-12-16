using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="InitializerVisitor"/>. Spec § 4.3 — chop_always when ≥ 1
/// element. Empty <c>{ }</c> stays inline. Plan 2 / Task 17. The "Add trailing
/// comma" rule (spec § 4.6 line 231) is a Plan 3 syntax rewrite; Plan 2
/// preserves the author's trailing-comma choice.
/// </summary>
public class InitializerVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void An_Entry_Keeps_Both_Its_Own_Comment_And_The_One_On_Its_Comma()
    {
        // Audit RF3 (2026-12-13): `A = 1 /* x */, // y` kept one of the two comments, and the
        // round-trip check refused the file. Both follow the comma, the entry's own first.
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Widget { A = 1 /* x */, // y\n B = 2 }");

        Assert
            .Equal(
                "\n{\n    A = 1, /* x */ // y\n    B = 2\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Collection_Initializer_Chops()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new List<int> { 1, 2, 3 }""");

        Assert
            .Equal(
                "\n{\n    1,\n    2,\n    3\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Empty_Initializer_Renders_Inline_Braces()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Point { }");

        Assert
            .Equal(
                " { }",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Nested_Initializer_Indents_Inside_Outer()
    {
        // Outer brace at the caller's level, outer elements at +1; the inner
        // brace aligns with the element line it sits on, inner sub-elements one
        // level deeper still. Trailing-comma rule unchanged — preserved as authored.
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Outer { Inner = new Inner { X = 1 } }""");

        Assert
            .Equal(
                "\n{\n    Inner\n        = new Inner\n        {\n            X = 1\n        }\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Object_Initializer_With_Author_Trailing_Comma_Preserved()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Point { X = 1, Y = 2, }""");

        Assert
            .Equal(
                "\n{\n    X = 1,\n    Y = 2,\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Object_Initializer_Without_Trailing_Comma_Preserved()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                """new Point { X = 1, Y = 2 }""");

        Assert
            .Equal(
                "\n{\n    X = 1,\n    Y = 2\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    [Fact]
    public void Single_Element_Initializer_Still_Chops()
    {
        var initializerExpressionSyntax
            = ParseInitializer(
                "new Point { X = 1 }");

        Assert
            .Equal(
                "\n{\n    X = 1\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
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

        Assert
            .Equal(
                "\n{\n    A = 1, /* x */ // y\n    B = 2\n}",
                _renderer
                    .Render(
                        InitializerVisitor
                            .Build(
                                initializerExpressionSyntax)));
    }

    private static InitializerExpressionSyntax ParseInitializer(
        string source)
    {
        var objectCreationExpressionSyntax
            = (ObjectCreationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    source);

        return objectCreationExpressionSyntax
            .Initializer!;
    }
}
