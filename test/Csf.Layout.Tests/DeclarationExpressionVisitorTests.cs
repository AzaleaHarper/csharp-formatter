using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="DeclarationExpressionVisitor"/>: a parenthesized designation of two or more
/// designators chops (spec § 3); <c>out var x</c> stays inline.
/// </summary>
public class DeclarationExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Out_Var_Discard_Renders_Inline()
    {
        // `_` as the designator is DiscardDesignationSyntax, not parenthesized;
        // inline path.
        var declarationExpressionSyntax
            = ParseDeclarationExpression(
                """F(out var _)""");

        Assert.Equal(
            "var _",
            _renderer
                .Render(
                    DeclarationExpressionVisitor.Build(
                        declarationExpressionSyntax)));
    }

    [Fact]
    public void Out_Var_Single_Variable_Renders_Inline()
    {
        var declarationExpressionSyntax
            = ParseDeclarationExpression(
                """F(out var x)""");

        Assert.Equal(
            "var x",
            _renderer
                .Render(
                    DeclarationExpressionVisitor.Build(
                        declarationExpressionSyntax)));
    }

    [Fact]
    public void Var_Deconstruction_Three_Designators_Chops()
    {
        var declarationExpressionSyntax
            = ParseDeclarationExpression(
                """var (a, b, c) = T()""");

        Assert.Equal(
            "var (\n    a,\n    b,\n    c)",
            _renderer
                .Render(
                    DeclarationExpressionVisitor.Build(
                        declarationExpressionSyntax)));
    }

    [Fact]
    public void Var_Deconstruction_Two_Designators_Chops()
    {
        var declarationExpressionSyntax
            = ParseDeclarationExpression(
                """var (a, b) = T()""");

        Assert.Equal(
            "var (\n    a,\n    b)",
            _renderer
                .Render(
                    DeclarationExpressionVisitor.Build(
                        declarationExpressionSyntax)));
    }

    private static DeclarationExpressionSyntax ParseDeclarationExpression(
        string source)
    {
        // DeclarationExpressionSyntax doesn't surface as a top-level expression
        // parse; we extract it by walking the parsed expression tree. Both forms
        // tested here (`F(out var x)` and `var (a, b) = T()`) have the
        // declaration as a descendant.
        var expressionSyntax
            = SyntaxFactory.ParseExpression(
                source);

        return expressionSyntax
            .DescendantNodesAndSelf()
            .OfType<DeclarationExpressionSyntax>()
            .First();
    }
}
