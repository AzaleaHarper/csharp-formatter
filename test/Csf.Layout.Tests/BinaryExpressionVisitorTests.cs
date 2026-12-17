using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BinaryExpressionVisitor"/>: <see cref="BinaryExpressionVisitor.Build"/>
/// breaks a chain of two or more operators, or of <c>&amp;&amp;</c>, <c>||</c> or <c>??</c>,
/// one operand per line at a one-level (+4) indent with the operator at the START of every
/// continuation line, and keeps any other chain whole while it fits
/// (<see cref="BinaryExpressionVisitor.BuildWhole"/>).
/// </summary>
public class BinaryExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Build_Null_Coalesce_Chain_Wraps_Each_Operator()
    {
        // The first operand stays on the line the chain starts on (`= a ?? b ?? c`), every
        // subsequent `??` on its own continuation line.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a ?? b ?? c""");

        Assert
            .Equal(
                "a\n    ?? b\n    ?? c",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Build_Wraps_Continuations_At_Flat_Plus_Four()
    {
        // The first operand stays on its line; each later operator wraps onto its own line at
        // a flat one-level (+4) indent.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a + b + c""");

        Assert
            .Equal(
                "a\n    + b\n    + c",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void BuildWhole_Keeps_A_Line_Of_Exactly_Eighty_Columns()
    {
        var expression
            = "firstQuantityValueFromTheOrder * secondQuantityValueFromTheOrderAndIts";

        var padded
            = expression + new string ('x', 80 - expression.Length);

        Assert
            .Equal(
                padded,
                RenderInline(
                    padded));
    }

    [Theory]
    [InlineData("someLongValueFromTheRequestBody is SomeVeryLongTypeNameThatGoesPastEighty")]
    [InlineData("someLongValueFromTheRequestBody as SomeVeryLongTypeNameThatGoesPastEighty")]
    [InlineData("""firstQuantityValueFromTheOrder /* why */ * secondQuantityValueFromTheOrderAndIts""")]
    public void BuildWhole_Keeps_A_Type_Test_Or_A_Binary_Holding_A_Comment_On_One_Line(
        string expression)
    {
        Assert
            .Equal(
                expression,
                RenderInline(
                    expression));
    }

    [Fact]
    public void BuildWhole_Preserves_Verbatim_Interpolated_String_With_Leading_Escaped_Quote()
    {
        // Issue #238: NormalizeWhitespace() injects a space inside a verbatim interpolated
        // string whose first content is an escaped quote — `@$"""{x}"` -> `@$" ""{x}"`.
        // A concat chain containing one must render structurally so the string stays exact.
        // expression == x" + @$"""{key}"":{val}," + "y  (escaped-quote literals around it).
        var expression
            = "\"x\" + @$\"\"\"{key}\"\":{val},\" + \"y\"";

        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    expression);

        Assert
            .Equal(
                expression,
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .BuildWhole(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void BuildWhole_Renders_The_Whole_Expression_On_One_Line()
    {
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a + b + c""");

        Assert
            .Equal(
                "a + b + c",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .BuildWhole(
                                binaryExpressionSyntax)));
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
    public void BuildWhole_Wraps_A_Binary_Holding_A_Line_Comment_Its_Wrapped_Form_Places(
        string expression,
        string expected)
    {
        // Audit RF3c (2026-12-16): the flat text of such a binary carries the comment's line
        // break and whatever indentation the source had after it; the wrapped form puts the
        // comment where it belongs and the operator one level in.
        Assert
            .Equal(
                expected,
                RenderInline(
                    expression));
    }

    [Fact]
    public void BuildWhole_Wraps_A_Binary_Whose_Operand_Holds_A_Line_Comment_Its_Own_Layout_Places()
    {
        // The comment sits inside the operand, after an argument's comma: the operand's own
        // layout (the argument list) keeps it, and the chain wraps at its operator; the flat
        // text would have carried the source's line break and indentation.
        Assert
            .Equal(
                "Count(\n    x, // why\n    y)\n    > 1",
                RenderInline(
                    "Count(x, // why\n y) > 1"));
    }

    [Fact]
    public void BuildWhole_Wraps_At_Its_Operator_When_The_Line_Does_Not_Fit()
    {
        // 84 columns on one line: the operator leads a continuation line one level in.
        Assert
            .Equal(
                "firstQuantityValueFromTheOrder\n    * secondQuantityValueFromTheOrderAndItsMuchLongerName",
                RenderInline(
                    """firstQuantityValueFromTheOrder * secondQuantityValueFromTheOrderAndItsMuchLongerName"""));
    }

    private string RenderInline(
        string expression)
        => _renderer
            .Render(
                BinaryExpressionVisitor
                    .BuildWhole(
                        (BinaryExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                expression)));

    [Fact]
    public void A_Single_Comparison_Stays_Whole()
    {
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a == b""");

        Assert
            .Equal(
                "a == b",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Mixed_Operators_Are_Not_Flattened()
    {
        // a + b - c parsed as (a + b) - c. Top operator is `-`, so the left operand is
        // the whole `a + b` subtree (kept whole as a nested operand) and the right is `c`.
        // No flattening across differing operators.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a + b - c""");

        Assert
            .Equal(
                "a + b\n    - c",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Chain_Flattens_To_One_Operand_Per_Line()
    {
        // `??` is right-associative: a ?? b ?? c ?? d parses as a ?? (b ?? (c ?? d)).
        // The chain must still flatten to one operand per line — a left-spine walk
        // would render `?? b ?? c ?? d` flat on a single continuation line.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a ?? b ?? c ?? d""");

        Assert
            .Equal(
                "a\n    ?? b\n    ?? c\n    ?? d",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Parenthesized_Operand_Keeps_Author_Grouping()
    {
        // Explicit parens are a ParenthesizedExpressionSyntax — the flatten stops
        // there, so the author's grouping survives as a single operand, which breaks
        // inside its parentheses as a `??` chain does anywhere.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a ?? (b ?? c)""");

        Assert
            .Equal(
                "a\n    ?? (b\n        ?? c)",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Wraps()
    {
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x ?? y""");

        Assert
            .Equal(
                "x\n    ?? y",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Same_Operator_Chain_Flattens_To_One_Operand_Per_Line()
    {
        // a + b + c parsed as (a + b) + c — flattens to one operand list; every
        // continuation line sits at the same flat one-level (+4) indent.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a + b + c""");

        Assert
            .Equal(
                "a\n    + b\n    + c",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void A_Single_Sum_Stays_Whole()
    {
        // One arithmetic operator: whole on its line (spec § 9).
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """1 + 2""");

        Assert
            .Equal(
                "1 + 2",
                _renderer
                    .Render(
                        BinaryExpressionVisitor
                            .Build(
                                binaryExpressionSyntax)));
    }

    [Fact]
    public void Wrapped_Continuation_Indents_Are_All_Multiples_Of_Four()
    {
        // Every continuation line's leading-space count must be divisible by 4 — no
        // 2-column operator-alignment hang anywhere.
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """a + b + c""");

        var rendered
            = _renderer
                .Render(
                    BinaryExpressionVisitor
                        .Build(
                            binaryExpressionSyntax));

        foreach (var line in rendered
                .Split(
                    '\n'))
        {
            Assert
                .Equal(
                    0,
                    LeadingSpaces(line) % 4);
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
