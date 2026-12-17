using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ConditionalAccessVisitor"/>. Plan 2 / Task 15. Chain-chop
/// (spec § 4) for <c>?.</c>-chains is deferred to Task 17.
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
            = SemanticContext.Enter(
                indentUnit: "\t",
                model: null);

        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """c?.Inner?.Value""");

        Assert.Equal(
            "c\n\t?.Inner\n\t?.Value",
            new DocRenderer(
                indentStyle: IndentStyle.Tab)
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Chopped_Links_Call_Arguments_Chop_As_A_Dot_Chains_Do()
    {
        // Audit L1 (2026-12-13): the link was text, so its arguments could not chop and an
        // 88-column line was kept. The argument list is built as a `.` chain link's is, one
        // argument per line a level past the link.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """widget?.Configure(first, second)""");

        Assert.Equal(
            "widget\n    ?.Configure(\n        first,\n        second)",
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Comment_Between_Two_Links_Rides_On_The_First_Links_Line()
    {
        // Audit RF3 (2026-12-13): the comment after `Inner` was lost and the file refused.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """w?.Inner /* mid */ ?.Inner""");

        Assert.Equal(
            "w\n    ?.Inner /* mid */\n    ?.Inner",
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Line_Comment_Between_Two_Links_Ends_The_First_Links_Line()
    {
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                "w?.Inner // first\n ?.Inner");

        Assert.Equal(
            "w\n    ?.Inner // first\n    ?.Inner",
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Theory]
    [InlineData(
        "o?.Reset()",
        "o?.Reset()")]
    [InlineData(
        "Make()?.Id",
        "Make()?.Id")]
    [InlineData(
        "Make(1)?.Id",
        "Make(\n    1)\n    ?.Id")]
    [InlineData(
        "Make(1)?.Reset()",
        "Make(\n    1)\n    ?.Reset()")]
    [InlineData(
        "o?.Reset(1)",
        "o\n    ?.Reset(\n        1)")]
    public void A_Single_Access_Leaves_Its_Receiver_Only_When_The_Receiver_Breaks(
        string expression,
        string expected)
    {
        // An argument-free call is an atom with its receiver as a member is (spec § 3); after
        // a receiver that breaks the one link starts a line of its own (spec § 4).
        Assert.Equal(
            expected,
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                            expression))));
    }

    [Fact]
    public void Conditional_Element_Access_Is_One_Unit()
    {
        // An element access is one unit with its receiver (spec § 3), through `?` too.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """a?[0]""");

        Assert.Equal(
            "a?[0]",
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void Single_Conditional_Member_Access_Is_An_Atom()
    {
        // As with a `.` chain, one `?.` link with no argument list is an atom (spec § 3).
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """s?.Length""");

        Assert.Equal(
            "s?.Length",
            _renderer
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }
}
