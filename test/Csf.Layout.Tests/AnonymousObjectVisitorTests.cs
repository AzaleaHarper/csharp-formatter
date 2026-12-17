using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// An anonymous object's members form an Allman brace block, braces aligned with the enclosing
/// statement and members one level deeper: the shape of an object initializer and a <c>with</c>.
/// </summary>
public class AnonymousObjectVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Anonymous_Object_Aligns_Member_Braces_With_Caller()
    {
        var anonymousObjectCreationExpressionSyntax
            = (AnonymousObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                """new { Name = "x", Count = 2 }""");

        Assert.Equal(
            "new\n{\n    Name = \"x\",\n    Count = 2\n}",
            _renderer
                .Render(
                    AnonymousObjectVisitor.Build(
                        anonymousObjectCreationExpressionSyntax)));
    }

    [Fact]
    public void Anonymous_Object_Without_Name_Equals_Renders_Bare_Member()
    {
        var anonymousObjectCreationExpressionSyntax
            = (AnonymousObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression(
                """new { value, Count = 2 }""");

        Assert.Equal(
            "new\n{\n    value,\n    Count = 2\n}",
            _renderer
                .Render(
                    AnonymousObjectVisitor.Build(
                        anonymousObjectCreationExpressionSyntax)));
    }
}
