using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="CastVisitor"/>. Spec § 4.9 — no space inside the parentheses,
/// no space between the closing paren and the expression. Plan 2 / Task 16.
/// </summary>
public class CastVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Cast_Of_Member_Access_Recurses_Through_Dispatcher()
    {
        // `X` is an upper-case identifier — treated as a type by the casing heuristic,
        // so `X.Value` stays inline and the test isolates the cast dispatcher wiring.
        var castExpressionSyntax
            = (CastExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(string)X.Value""");

        Assert
            .Equal(
                "(string)X.Value",
                _renderer
                    .Render(
                        CastVisitor
                            .Build(
                                castExpressionSyntax)));
    }

    [Fact]
    public void Cast_To_Qualified_Type_Renders_Type_Verbatim()
    {
        var castExpressionSyntax
            = (CastExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(System.Int32)o""");

        Assert
            .Equal(
                "(System.Int32)o",
                _renderer
                    .Render(
                        CastVisitor
                            .Build(
                                castExpressionSyntax)));
    }

    [Fact]
    public void Simple_Cast_Has_No_Space_After_Closing_Paren()
    {
        var castExpressionSyntax
            = (CastExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(int)o""");

        Assert
            .Equal(
                "(int)o",
                _renderer
                    .Render(
                        CastVisitor
                            .Build(
                                castExpressionSyntax)));
    }
}
