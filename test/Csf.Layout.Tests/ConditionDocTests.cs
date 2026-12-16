using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="ConditionDoc.IsCompound"/>: the conditions an if chops by their shape, the
/// same set a <c>when</c> clause chops (<see cref="WhenClauseLayout"/>).
/// </summary>
public class ConditionDocTests
{
    [Fact]
    public void An_Own_Line_Comment_After_An_Operator_Goes_Above_The_Operators_Line()
    {
        // Audit RF3 (2026-12-13): the comment at the start of the operand after `&&` was lost
        // and the round-trip check refused the file. It goes above the operator's line, as
        // BinaryExpressionVisitor places it.
        Assert
            .Equal(
                "(a\n    // right\n    && b)",
                RenderCondition(
                    "if (a &&\n // right\n b) { }"));
    }

    [Fact]
    public void An_Own_Line_Comment_Before_An_Operator_Goes_Above_The_Operators_Line()
        => Assert
            .Equal(
                "(a\n    // before\n    && b)",
                RenderCondition(
                    "if (a\n // before\n && b) { }"));

    private static string RenderCondition(
        string statement)
    {
        var ifStatementSyntax
            = (IfStatementSyntax)SyntaxFactory
                .ParseStatement(
                    statement);

        return new DocRenderer()
            .Render(
                ConditionDoc
                    .Build(
                        ifStatementSyntax.OpenParenToken,
                        ifStatementSyntax.Condition));
    }

    [Theory]
    [InlineData(
        "a && b",
        true)]
    [InlineData(
        "a == 1 || b",
        true)]
    [InlineData(
        "(a && b)",
        true)]
    [InlineData(
        "!(a || b)",
        true)]
    [InlineData(
        "a",
        false)]
    [InlineData(
        "!a",
        false)]
    [InlineData(
        "(a)",
        false)]
    [InlineData(
        "!(a)",
        false)]
    [InlineData(
        "a ?? b",
        false)]
    [InlineData(
        "a & b",
        false)]
    [InlineData(
        "x is A or B",
        false)]
    [InlineData(
        "item.Owner.IsReady",
        false)]
    public void IsCompound_Is_True_For_A_Compound_Logical_Seen_Through_Parentheses_And_Negation(
        string condition,
        bool expected)
        => Assert
            .Equal(
                expected,
                ConditionDoc
                    .IsCompound(
                        SyntaxFactory
                            .ParseExpression(
                                condition)));
}
