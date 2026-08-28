using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ConditionalAccessVisitor"/>. Plan 2 / Task 15. Chain-chop
/// (spec § 4.4) for <c>?.</c>-chains is deferred to Task 17.
/// </summary>
public class ConditionalAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Conditional_Element_Access_Chops_On_Value_Receiver()
    {
        // Spec 4.4: identical treatment to `.`-chains — a value receiver's
        // single link chops (#303 ruling 2, 2026-08-27).
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a?[0]""");

        Assert
            .Equal(
                "a\n    ?[0]",
                _renderer
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void Single_Conditional_Member_Access_Chops_On_Value_Receiver()
    {
        // Spec 4.4: identical treatment to `.`-chains — a value receiver's
        // single link chops (#303 ruling 2, 2026-08-27).
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """s?.Length""");

        Assert
            .Equal(
                "s\n    ?.Length",
                _renderer
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }
}
