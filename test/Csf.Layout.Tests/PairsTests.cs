using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Pairs"/> and the <see cref="Atoms"/> cases the pair rule leans on:
/// two atoms joined by one operator, whichever operator, are a pair, an operand that opens a
/// block counting as an atom; an operand with parts (a pair, a parenthesised expression, a
/// call, a chain) makes the chain no pair.
/// </summary>
public class PairsTests
{
    [Theory]
    [InlineData("o == new Order { Id = 1 }")]
    [InlineData("a + new Order { Id = 1 }")]
    [InlineData("o == new() { Id = 1 }")]
    [InlineData("o.Tags == [1, 2]")]
    [InlineData("o == new { Id = 1 }")]
    [InlineData("a == new[] { 1, 2 }")]
    [InlineData("a ?? b switch { 1 => 2, _ => 3 }")]
    [InlineData("o == template with { Id = 1 }")]
    public void An_Operand_That_Opens_A_Block_Counts_As_An_Atom(
        string expression)
    {
        Assert.True(
            Pairs.IsPair(
                Parse(
                    expression)));
    }

    [Theory]
    [InlineData("a + b > 0")]
    [InlineData("a + b * c")]
    [InlineData("(a * b) * (c * d)")]
    [InlineData("a && b > 0")]
    [InlineData("a ?? b ?? c")]
    [InlineData("name ?? Fallback(1)")]
    [InlineData("Make(1) + Make(2)")]
    [InlineData("o.Owner.Id == v")]
    [InlineData("o.Items[i].Id == v")]
    [InlineData("a + (ok ? 1 : 2)")]
    [InlineData("o is int or long || c")]
    [InlineData("value is int[] [1, 2] || c")]
    [InlineData("o == new Order(1, 2) { Id = 1 }")]
    [InlineData("o == new Order { Id = 1 } && c")]
    [InlineData("Make(1).Reset() == v")]
    [InlineData("this.Items.Clear() == v")]
    [InlineData("Guid.NewGuid().ToString() == v")]
    public void An_Operand_With_Parts_Makes_No_Pair(
        string expression)
    {
        Assert.False(
            Pairs.IsPair(
                Parse(
                    expression)));
    }

    [Theory]
    [InlineData(
        "o is Order",
        true)]
    [InlineData(
        "o as Order",
        true)]
    [InlineData(
        "grid[row].Length",
        true)]
    [InlineData(
        "field",
        true)]
    [InlineData(
        "Make(1) is Order",
        false)]
    [InlineData(
        "value is int[] [1, 2]",
        false)]
    [InlineData(
        "o.Items[i].Id",
        false)]
    [InlineData(
        "a + b",
        false)]
    [InlineData(
        "o.Reset()",
        true)]
    [InlineData(
        "base.Sound()",
        true)]
    [InlineData(
        "this.Items.Clear()",
        false)]
    [InlineData(
        "Open()",
        true)]
    [InlineData(
        "Make().Id",
        true)]
    [InlineData(
        "Make().Reset()",
        true)]
    [InlineData(
        "Make(1).Id",
        false)]
    [InlineData(
        "Make(1).Reset()",
        false)]
    [InlineData(
        "Guid.NewGuid().ToString()",
        false)]
    [InlineData(
        "o?.Reset()",
        true)]
    [InlineData(
        "o?.Reset(1)",
        false)]
    [InlineData(
        "_arr[0].Reset()",
        true)]
    [InlineData(
        "s[1..^1]",
        true)]
    [InlineData(
        "s[2..]",
        true)]
    [InlineData(
        "s[..]",
        true)]
    [InlineData(
        "s[Compute(1)..]",
        false)]
    [InlineData(
        "s[i + 1]",
        false)]
    public void The_Atoms_The_Pair_Rule_Leans_On(
        string expression,
        bool expected)
    {
        Assert.Equal(
            expected,
            Atoms.IsAtom(
                SyntaxFactory.ParseExpression(
                    expression)));
    }

    [Theory]
    [InlineData(
        "int or long",
        true)]
    [InlineData(
        "> 0 and < 10",
        true)]
    [InlineData(
        "not null and not 0",
        true)]
    [InlineData(
        "int or long or short",
        false)]
    [InlineData(
        "1 or > 5 and < 10",
        false)]
    [InlineData(
        "{ Id: 1 } or null",
        false)]
    public void Two_Atom_Patterns_Joined_By_One_Combinator_Are_A_Pair(
        string pattern,
        bool expected)
    {
        var parsed
            = (BinaryPatternSyntax)((IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                $"o is {pattern}"))
                .Pattern;

        Assert.Equal(
            expected,
            Pairs.IsPair(
                parsed));
    }

    [Theory]
    [InlineData("i < n")]
    [InlineData("a + b")]
    [InlineData("count == 1")]
    [InlineData("x & Mask")]
    [InlineData("a && b")]
    [InlineData("o.Ok || c")]
    [InlineData("name ?? \"none\"")]
    [InlineData("o is Order || c")]
    [InlineData("o as Order ?? fallback")]
    [InlineData("column < grid[row].Length")]
    [InlineData("field == default")]
    [InlineData("_arr[0] + o.Items[i]")]
    public void Two_Atoms_Joined_By_One_Operator_Are_A_Pair(
        string expression)
    {
        Assert.True(
            Pairs.IsPair(
                Parse(
                    expression)));
    }

    private static BinaryExpressionSyntax Parse(
        string expression)
        => (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
            expression);
}
