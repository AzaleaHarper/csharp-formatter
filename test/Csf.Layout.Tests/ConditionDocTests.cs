using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="ConditionDoc.IsCompound"/>: the conditions an if chops by their shape, the
/// same set a <c>when</c> clause chops (<see cref="WhenClauseLayout"/>).
/// </summary>
public class ConditionDocTests
{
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
