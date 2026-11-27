using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="CollectionExpressionVisitor"/>. Spec § 4.3 — chop_always
/// when ≥ 1 element. Plan 2 / Task 17. C# 12 collection expressions:
/// <c>[1, 2, 3]</c>, <c>[..source]</c>.
/// </summary>
public class CollectionExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Block_Form_Puts_Brackets_On_Their_Own_Lines()
    {
        // The block form is for a collection expression used as an initializer
        // value: `[` and `]` each sit on their own line, aligned with the
        // enclosing statement, elements one level deeper — the same Allman shape
        // as object-initializer braces. The leading hard line lets the caller
        // place `[` below the `= ` on the previous line.
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[1, 2, 3]""");

        Assert
            .Equal(
                "\n[\n    1,\n    2,\n    3\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .BuildBlock(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void Block_Form_Single_Element_Puts_Brackets_On_Their_Own_Lines()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[5]""");

        Assert
            .Equal(
                "\n[\n    5\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .BuildBlock(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void Empty_Collection_Expression_Renders_Inline()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[]""");

        Assert
            .Equal(
                "[]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void Multi_Element_Collection_Expression_Chops_No_Trailing_Comma()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[1, 2, 3]""");

        Assert
            .Equal(
                "[\n    1,\n    2,\n    3\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void Single_Element_Collection_Expression_Chops()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[1]""");

        Assert
            .Equal(
                "[\n    1\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void Spread_Element_Renders_With_DotDot_Prefix()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[..source]""");

        Assert
            .Equal(
                "[\n    ..source\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void With_Element_Chops_Its_Arguments_Like_An_Invocation()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[with (comparer, 4), "a", ..rest]""");

        Assert
            .Equal(
                "[\n    with(\n        comparer,\n        4),\n    \"a\",\n    ..rest\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }

    [Fact]
    public void With_Element_Without_Arguments_Stays_Inline()
    {
        var collectionExpressionSyntax
            = (CollectionExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """[with(), 1]""");

        Assert
            .Equal(
                "[\n    with(),\n    1\n]",
                _renderer
                    .Render(
                        CollectionExpressionVisitor
                            .Build(
                                collectionExpressionSyntax)));
    }
}
