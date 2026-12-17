using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BinaryExpressionVisitor"/>: <see cref="BinaryExpressionVisitor.Build"/>
/// writes a pair (two atoms, one operator, whichever operator) whole, however long, and
/// breaks any other chain one operand per line at a one-level (+4) indent with the operator
/// at the START of every continuation line; a type test follows its operand's last line.
/// </summary>
public class BinaryExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Chain_Whose_Operand_Holds_A_Line_Comment_Its_Own_Layout_Places_Breaks()
    {
        // The comment sits inside the operand, after an argument's comma: the operand's own
        // layout (the argument list) keeps it, and the chain breaks at its operator.
        Assert.Equal(
            "Count(\n    x, // why\n    y)\n    > 1",
            Render(
                "Count(x, // why\n y) > 1"));
    }

    [Theory]
    [InlineData(
        "a // first\n && b",
        "a // first\n    && b")]
    [InlineData(
        "a\n // before\n && b",
        "a\n    // before\n    && b")]
    [InlineData(
        "a &&\n // after\n b",
        "a\n    // after\n    && b")]
    [InlineData(
        "firstQuantity /* why */ * secondQuantity",
        "firstQuantity /* why */\n    * secondQuantity")]
    public void A_Pair_Holding_A_Comment_Only_The_Broken_Form_Places_Breaks(
        string expression,
        string expected)
    {
        // Audit RF3c (2026-12-16): the flat text of such a binary carries the comment's line
        // break and whatever indentation the source had after it; the broken form puts the
        // comment where it belongs and the operator one level in.
        Assert.Equal(
            expected,
            Render(
                expression));
    }

    [Fact]
    public void A_Pair_Preserves_Verbatim_Interpolated_String_With_Leading_Escaped_Quote()
    {
        // Issue #238: NormalizeWhitespace() injects a space inside a verbatim interpolated
        // string whose first content is an escaped quote — `@$"""{x}"` -> `@$" ""{x}"`.
        // A pair holding one is built operand by operand so the string stays exact.
        // expression == x" + @$"""{key}"":{val},"  (escaped-quote literals around it).
        var expression
            = "\"x\" + @$\"\"\"{key}\"\":{val},\"";

        Assert.Equal(
            expression,
            Render(
                expression));
    }

    [Theory]
    [InlineData("a == b")]
    [InlineData("1 + 2")]
    [InlineData("a && b")]
    [InlineData("a || b")]
    [InlineData("name ?? \"none\"")]
    [InlineData("x & Mask")]
    [InlineData("o.Ok || c")]
    [InlineData("firstQuantityValueFromTheOrder * secondQuantityValueFromTheOrderAndItsMuchLongerName")]
    public void A_Pair_Stays_Whole_Whatever_The_Operator_And_The_Width(
        string expression)
    {
        // Two atoms joined by one operator are a pair (spec § 3); the width plays no part.
        Assert.Equal(
            expression,
            Render(
                expression));
    }

    [Fact]
    public void A_Type_Test_Follows_Its_Operand_On_Its_Last_Line()
    {
        // The operand breaks as it would anywhere; ` as T` is a postfix on its last line.
        Assert.Equal(
            "Weigh(\n    2,\n    1) as object",
            Render(
                "Weigh(2, 1) as object"));
    }

    [Theory]
    [InlineData("someLongValueFromTheRequestBody is SomeVeryLongTypeNameThatGoesPastEighty")]
    [InlineData("someLongValueFromTheRequestBody as SomeVeryLongTypeNameThatGoesPastEighty")]
    public void A_Type_Test_On_An_Atom_Stays_Whole(
        string expression)
    {
        Assert.Equal(
            expression,
            Render(
                expression));
    }

    [Theory]
    [InlineData(
        "o == new Order { Id = 1 }",
        "o == new Order\n{\n    Id = 1\n}")]
    [InlineData(
        "a + new Order { Id = 1 }",
        "a + new Order\n{\n    Id = 1\n}")]
    [InlineData(
        "o.Tags == [1, 2]",
        "o.Tags ==\n[\n    1,\n    2\n]")]
    [InlineData(
        "a ?? b switch { 1 => 2, _ => 3 }",
        "a ?? b switch\n{\n    1 => 2,\n    _ => 3\n}")]
    [InlineData(
        "o == new Order(1, 2) { Id = 1 }",
        "o\n    == new Order(\n        1,\n        2)\n    {\n        Id = 1\n    }")]
    public void An_Operand_That_Opens_A_Block_Keeps_The_Pair_On_One_Line(
        string expression,
        string expected)
    {
        // The block opens below the pair's line at that line's indent, a collection's `[`
        // included (spec § 3); an operand with parts before its block breaks the chain as any
        // operand with parts does.
        Assert.Equal(
            expected,
            Render(
                expression));
    }

    [Theory]
    [InlineData(
        "a + b > 0",
        "a + b\n    > 0")]
    [InlineData(
        "a + b * c",
        "a\n    + b * c")]
    [InlineData(
        "(a * b) * (c * d)",
        "(a * b)\n    * (c * d)")]
    [InlineData(
        "a && b > 0",
        "a\n    && b > 0")]
    [InlineData(
        "name ?? Fallback(1)",
        "name\n    ?? Fallback(\n        1)")]
    [InlineData(
        "Make(1) + a",
        "Make(\n    1)\n    + a")]
    public void An_Operand_With_Parts_Breaks_The_Chain(
        string expression,
        string expected)
    {
        // A pair, a parenthesised expression or a call is not an atom, so the chain around
        // it breaks with the pair itself kept whole (spec § 3).
        Assert.Equal(
            expected,
            Render(
                expression));
    }

    private string Render(
        string expression)
        => _renderer
            .Render(
                BinaryExpressionVisitor.Build(
                    (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                        expression)));

    [Fact]
    public void Build_Null_Coalesce_Chain_Wraps_Each_Operator()
    {
        // The first operand stays on the line the chain starts on (`= a ?? b ?? c`), every
        // subsequent `??` on its own continuation line.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a ?? b ?? c""");

        Assert.Equal(
            "a\n    ?? b\n    ?? c",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Build_Wraps_Continuations_At_Flat_Plus_Four()
    {
        // The first operand stays on its line; each later operator wraps onto its own line at
        // a flat one-level (+4) indent.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a + b + c""");

        Assert.Equal(
            "a\n    + b\n    + c",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Mixed_Operators_Are_Not_Flattened()
    {
        // a + b - c parsed as (a + b) - c. Top operator is `-`, so the left operand is
        // the whole `a + b` subtree (kept whole as a nested operand) and the right is `c`.
        // No flattening across differing operators.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a + b - c""");

        Assert.Equal(
            "a + b\n    - c",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Chain_Flattens_To_One_Operand_Per_Line()
    {
        // `??` is right-associative: a ?? b ?? c ?? d parses as a ?? (b ?? (c ?? d)).
        // The chain must still flatten to one operand per line — a left-spine walk
        // would render `?? b ?? c ?? d` flat on a single continuation line.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a ?? b ?? c ?? d""");

        Assert.Equal(
            "a\n    ?? b\n    ?? c\n    ?? d",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Parenthesized_Operand_Keeps_Author_Grouping()
    {
        // Explicit parens are a ParenthesizedExpressionSyntax — the flatten stops
        // there, so the author's grouping survives as a single operand with parts, which
        // breaks the outer chain while the pair inside the parentheses stays whole.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a ?? (b ?? c)""");

        Assert.Equal(
            "a\n    ?? (b ?? c)",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Same_Operator_Chain_Flattens_To_One_Operand_Per_Line()
    {
        // a + b + c parsed as (a + b) + c — flattens to one operand list; every
        // continuation line sits at the same flat one-level (+4) indent.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a + b + c""");

        Assert.Equal(
            "a\n    + b\n    + c",
            _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax)));
    }

    [Fact]
    public void Wrapped_Continuation_Indents_Are_All_Multiples_Of_Four()
    {
        // Every continuation line's leading-space count must be divisible by 4 — no
        // 2-column operator-alignment hang anywhere.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory.ParseExpression(
                """a + b + c""");

        var rendered
            = _renderer
                .Render(
                    BinaryExpressionVisitor.Build(
                        binaryExpressionSyntax));

        foreach (var line in rendered
            .Split(
                '\n'))
        {
            Assert.Equal(
                0,
                LeadingSpaces(
                    line)
                    % 4);
        }
    }

    private static int LeadingSpaces(
        string line)
    {
        var count
            = 0;

        while (count < line.Length
            && line[count] == ' ')
        {
            count++;
        }

        return count;
    }
}
