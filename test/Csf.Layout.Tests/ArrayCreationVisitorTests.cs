using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ArrayCreationVisitor"/>. Array creation (<c>new int[] { … }</c>,
/// <c>new[] { … }</c>) routes its brace initializer through <see cref="InitializerVisitor"/>
/// so the <c>{</c> / <c>}</c> align with the enclosing statement (Allman braces) and
/// the elements sit one level deeper. Plan 4 / Task 24a.
/// </summary>
public class ArrayCreationVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Explicit_Array_Creation_Aligns_Braces_With_Caller()
    {
        var arrayCreationExpressionSyntax
            = (ArrayCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                """new int[] { 1, 2 }""");

        Assert.Equal(
            "new int[]\n{\n    1,\n    2\n}",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        arrayCreationExpressionSyntax)));
    }

    [Fact]
    public void Explicit_Array_Creation_Without_Initializer_Renders_Header_Only()
    {
        var arrayCreationExpressionSyntax
            = (ArrayCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                """new int[3]""");

        Assert.Equal(
            "new int[3]",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        arrayCreationExpressionSyntax)));
    }

    [Fact]
    public void Implicit_Array_Creation_Aligns_Braces_With_Caller()
    {
        var implicitArrayCreationExpressionSyntax
            = (ImplicitArrayCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                """new[] { 1, 2, 3 }""");

        Assert.Equal(
            "new[]\n{\n    1,\n    2,\n    3\n}",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        implicitArrayCreationExpressionSyntax)));
    }

    [Fact]
    public void Implicit_Stackalloc_Takes_The_Initializer_Block()
    {
        Assert.Equal(
            "stackalloc[]\n{\n    1,\n    2\n}",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        SyntaxFactory.ParseExpression(
                            """stackalloc[] { 1, 2 }"""))));
    }

    [Fact]
    public void Stackalloc_With_Initializer_Takes_The_Initializer_Block()
    {
        Assert.Equal(
            "stackalloc byte[]\n{\n    1,\n    2\n}",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        SyntaxFactory.ParseExpression(
                            """stackalloc byte[] { 1, 2 }"""))));
    }

    [Fact]
    public void Stackalloc_Without_Initializer_Renders_Header_Only()
    {
        Assert.Equal(
            "stackalloc int[count]",
            _renderer
                .Render(
                    ArrayCreationVisitor.Build(
                        SyntaxFactory.ParseExpression(
                            """stackalloc int[count]"""))));
    }
}
