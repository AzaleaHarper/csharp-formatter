using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public class ConditionalAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Chopped_Link_Is_Indented_In_The_Files_Unit()
    {
        // Under tabs a link's indent is the unit SemanticContext carries for the file, never a
        // tab plus four spaces.
        using var scope
            = SemanticContext.Enter(
                indentUnit: "\t",
                model: null);

        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """c?.Inner?.Value""");

        Assert.Equal(
            "c\n\t?.Inner\n\t?.Value",
            new DocRenderer(indentStyle: IndentStyle.Tab)
                .Render(
                    ConditionalAccessVisitor.Build(
                        conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Chopped_Links_Call_Arguments_Chop_As_A_Dot_Chains_Do()
    {
        // The link's argument list is built as a `.` chain link's is, so it chops one argument per
        // line a level past the link however short.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """widget?.Settings.Configure(first, second)""");

        Assert.Equal(
            "widget\n    ?.Settings\n    .Configure(\n        first,\n        second)",
            _renderer.Render(
                ConditionalAccessVisitor.Build(
                    conditionalAccessExpressionSyntax)));
    }

    [Fact]
    public void A_Comment_Between_Two_Links_Rides_On_The_First_Links_Line()
    {
        // The comment after `Inner` is trivia the round-trip check needs kept.
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """w?.Inner /* mid */ ?.Inner""");

        Assert.Equal(
            "w\n    ?.Inner /* mid */\n    ?.Inner",
            _renderer.Render(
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
            _renderer.Render(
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
        "Make(1)?.Id")]
    [InlineData(
        "Make(1)?.Reset()",
        "Make(1)?.Reset()")]
    [InlineData(
        "o?.Reset(1)",
        "o?.Reset(1)")]
    public void A_Single_Access_Leaves_Its_Receiver_Only_When_The_Receiver_Breaks(
        string expression,
        string expected)
    {
        // An argument-free call is an atom with its receiver as a member is (spec § 3); after
        // a receiver that breaks the one link starts a line of its own (spec § 4).
        Assert.Equal(
            expected,
            _renderer.Render(
                ConditionalAccessVisitor.Build(
                    (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                        expression))));
    }

    [Fact]
    public void A_Single_Call_On_An_Atom_Keeps_Its_Link_And_Chops_Its_Arguments_From_There()
    {
        // `widget?.Configure(` stays whole as `widget.Configure(` does, its arguments one level
        // in from that line (spec § 4).
        var conditionalAccessExpressionSyntax
            = (ConditionalAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """widget?.Configure(first, second)""");

        Assert.Equal(
            "widget?.Configure(\n    first,\n    second)",
            _renderer.Render(
                ConditionalAccessVisitor.Build(
                    conditionalAccessExpressionSyntax)));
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
            _renderer.Render(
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
            _renderer.Render(
                ConditionalAccessVisitor.Build(
                    conditionalAccessExpressionSyntax)));
    }
}
