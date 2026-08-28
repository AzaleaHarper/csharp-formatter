using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="AnonymousObjectVisitor"/>. An anonymous object
/// (<c>new { Name = 1, Count = 2 }</c>) renders its member list as an Allman
/// brace block — <c>{</c> and <c>}</c> aligned with the enclosing statement,
/// members one level deeper — the same shape as object initializers and
/// <c>with</c> expressions. Before this visitor the construct fell through
/// <see cref="ExpressionVisitor"/>'s <c>NormalizeWhitespace</c> fallback, which
/// emitted the braces at column 0.
/// </summary>
public class AnonymousObjectVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Anonymous_Object_Aligns_Member_Braces_With_Caller()
    {
        var anonymousObjectCreationExpressionSyntax
            = (AnonymousObjectCreationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """new { Name = "x", Count = 2 }""");

        Assert
            .Equal(
                "new\n{\n    Name = \"x\",\n    Count = 2\n}",
                _renderer
                    .Render(
                        AnonymousObjectVisitor
                            .Build(
                                anonymousObjectCreationExpressionSyntax)));
    }

    [Fact]
    public void Anonymous_Object_Without_Name_Equals_Renders_Bare_Member()
    {
        var anonymousObjectCreationExpressionSyntax
            = (AnonymousObjectCreationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """new { value, Count = 2 }""");

        Assert
            .Equal(
                "new\n{\n    value,\n    Count = 2\n}",
                _renderer
                    .Render(
                        AnonymousObjectVisitor
                            .Build(
                                anonymousObjectCreationExpressionSyntax)));
    }
}
