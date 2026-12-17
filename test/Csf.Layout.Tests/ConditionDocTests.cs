using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="ConditionDoc"/>: a condition lays out as the same expression does anywhere, its
/// continuation lines one level in from the keyword's line (spec § 3), comments placed where
/// <see cref="BinaryExpressionVisitor"/> places them.
/// </summary>
public class ConditionDocTests
{
    [Theory]
    [InlineData(
        "if (o.Tags == [1, 2]) { }",
        "(o.Tags ==\n    [\n        1,\n        2\n    ])")]
    [InlineData(
        "if (o is [1, ..]) { }",
        "(o is\n    [\n        1,\n        ..\n    ])")]
    public void A_Collection_Or_List_Pattern_Opens_Its_Bracket_One_Level_In(
        string statement,
        string expected)
        => Assert.Equal(
            expected,
            RenderCondition(
                statement));

    [Fact]
    public void A_Pair_Whose_Operand_Opens_A_Block_Puts_The_Block_One_Level_In()
        => Assert.Equal(
            "(o == new Order\n    {\n        Id = 1\n    })",
            RenderCondition(
                "if (o == new Order { Id = 1 }) { }"));

    [Fact]
    public void A_Parenthesized_Sub_Group_Holding_A_Line_Comment_Keeps_Its_Parentheses()
        => Assert.Equal(
            "((a // first\n    && b)\n    || c)",
            RenderCondition(
                "if ((a // first\n && b) || c) { }"));

    [Fact]
    public void A_Sub_Group_Breaks_As_It_Would_Anywhere()
        => Assert.Equal(
            "(a /* mid */\n    && b\n    || c)",
            RenderCondition(
                "if (a /* mid */ && b || c) { }"));

    [Fact]
    public void A_Sub_Group_Holding_A_Line_Comment_Is_Laid_Out_With_Its_Comments()
    {
        // A `&&` chain inside an `||` chain breaks as it would anywhere, its operator line one
        // level in from the line it starts on, and each comment keeps its own line.
        Assert.Equal(
            "(a\n    // before\n    && b\n    // after\n    || c)",
            RenderCondition(
                "if (a\n // before\n && b ||\n // after\n c) { }"));
    }

    [Fact]
    public void An_Own_Line_Comment_After_An_Operator_Goes_Above_The_Operators_Line()
    {
        // Audit RF3 (2026-12-13): the comment at the start of the operand after `&&` was lost
        // and the round-trip check refused the file. It goes above the operator's line, as
        // BinaryExpressionVisitor places it.
        Assert.Equal(
            "(a\n    // right\n    && b)",
            RenderCondition(
                "if (a &&\n // right\n b) { }"));
    }

    [Fact]
    public void An_Own_Line_Comment_Before_An_Operator_Goes_Above_The_Operators_Line()
        => Assert.Equal(
            "(a\n    // before\n    && b)",
            RenderCondition(
                "if (a\n // before\n && b) { }"));

    private static string RenderCondition(
        string statement)
    {
        var ifStatementSyntax
            = (IfStatementSyntax)SyntaxFactory.ParseStatement(
                statement);

        return new DocRenderer()
            .Render(
                ConditionDoc.Build(
                    ifStatementSyntax.OpenParenToken,
                    ifStatementSyntax.Condition));
    }
}
