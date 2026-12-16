using Csf.Domain;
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
    public void A_Chopped_Link_Is_Indented_In_The_Files_Unit()
    {
        // Audit L2 (2026-12-13): under tabs a link got a tab plus four spaces. The link's
        // indent is text in the unit SemanticContext carries for the file.
        using var scope
            = SemanticContext
                .Enter(
                    indentUnit: "\t",
                    model: null);

        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """c?.Inner?.Value""");

        Assert
            .Equal(
                "c\n\t?.Inner\n\t?.Value",
                new DocRenderer(
                    indentStyle: IndentStyle.Tab)
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Chopped_Links_Call_Arguments_Chop_As_A_Dot_Chains_Do()
    {
        // Audit L1 (2026-12-13): the link was text, so its arguments could not chop and an
        // 88-column line was kept. The argument list is built as a `.` chain link's is, one
        // argument per line a level past the link.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """widget?.Configure(first, second)""");

        Assert
            .Equal(
                "widget\n    ?.Configure(\n        first,\n        second)",
                _renderer
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Comment_Between_Two_Links_Rides_On_The_First_Links_Line()
    {
        // Audit RF3 (2026-12-13): the comment after `Inner` was lost and the file refused.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """w?.Inner /* mid */ ?.Inner""");

        Assert
            .Equal(
                "w\n    ?.Inner /* mid */\n    ?.Inner",
                _renderer
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Line_Comment_Between_Two_Links_Ends_The_First_Links_Line()
    {
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "w?.Inner // first\n ?.Inner");

        Assert
            .Equal(
                "w\n    ?.Inner // first\n    ?.Inner",
                _renderer
                    .Render(
                        ConditionalAccessVisitor
                            .Build(
                                conditionalAccessExpressionSyntax)));
    }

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
