using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 9: no space inside the parentheses; the keyword sits against the opening one.
/// </summary>
public class CheckedExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Checked_Wraps_Expression_Without_Spaces_Inside_Parens()
    {
        var checkedExpressionSyntax
            = (CheckedExpressionSyntax)SyntaxFactory.ParseExpression(
                """checked(a + b)""");

        Assert.Equal(
            "checked(a + b)",
            _renderer
                .Render(
                    CheckedExpressionVisitor.Build(
                        checkedExpressionSyntax)));
    }

    [Fact]
    public void Unchecked_Wraps_Expression_Without_Spaces_Inside_Parens()
    {
        var checkedExpressionSyntax
            = (CheckedExpressionSyntax)SyntaxFactory.ParseExpression(
                """unchecked(a * b)""");

        Assert.Equal(
            "unchecked(a * b)",
            _renderer
                .Render(
                    CheckedExpressionVisitor.Build(
                        checkedExpressionSyntax)));
    }
}
