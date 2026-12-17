using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="SwitchExpressionVisitor"/>. Spec § 3 — every arm on its own line,
/// the result after <c>=&gt; </c> on the arm's line laid out as a <c>return</c> value is; a
/// <c>when</c> condition that is an atom or a pair stays on the pattern's line, any other
/// starts the next line one level in with <c>=&gt;</c> on a line of its own. The trailing
/// comma after the last arm follows the author's choice (the "Add trailing comma" rewriter
/// normalizes the input shape).
/// </summary>
public class SwitchExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Call_Condition_Holding_A_Comment_Chops_Below_The_Pattern()
    {
        // A call is no atom: `when` starts the next line and the call chops from there, its
        // comment-labelled argument on a line of its own.
        Assert.Equal(
            "x switch\n{\n    1\n        when Check(\n            /* strict: */ true)\n        => 1,\n    _ => 0\n}",
            Render(
                "x switch { 1 when Check(/* strict: */ true) => 1, _ => 0 }"));
    }

    [Fact]
    public void A_Call_Condition_Starts_Below_The_Pattern_And_Breaks_From_There()
    {
        Assert.Equal(
            "x switch\n{\n    ShipmentState.Held\n        when shipment\n"
                + "            .IsOverdueSinceTheLastCarrierScanWasRecordedAtTheDepot(\n"
                + "                today,\n                depot)\n"
                + "        => 4,\n"
                + "    _ => 0\n}",
            Render(
                "x switch { ShipmentState.Held when "
                    + "shipment.IsOverdueSinceTheLastCarrierScanWasRecordedAtTheDepot("
                    + "today, depot) => 4, _ => 0 }"));
    }

    [Fact]
    public void A_Chain_Condition_Starts_Below_The_Pattern()
    {
        Assert.Equal(
            "x switch\n{\n    Kind.Ready\n        when item\n            .Owner\n            .Name\n            .StartsWith(\n                \"x\")\n        => 1,\n    _ => 0\n}",
            Render(
                """x switch { Kind.Ready when item.Owner.Name.StartsWith("x") => 1, _ => 0 }"""));
    }

    [Fact]
    public void A_Collection_Result_Puts_The_Arrow_On_Its_Own_Line_And_The_Bracket_Below_It()
    {
        // `[` opens on the line below the arrow, which takes a line of its own one level in
        // from the pattern, after a `when` on the pattern line too (spec § 3).
        Assert.Equal(
            "x switch\n{\n    1\n        =>\n        [\n            1\n"
                + "        ],\n"
                + "    2 when ok\n        =>\n        [\n            2\n"
                + "        ],\n"
                + "    _ => []\n}",
            Render(
                "x switch { 1 => [1], 2 when ok => [2], _ => [] }"));
    }

    [Fact]
    public void A_Condition_Holding_A_Comment_Too_Long_For_Any_Line_Stays_One_Text()
    {
        // A pair stays on the pattern's line, and a comment inside it keeps it one text even
        // where no line fits: the broken form has no place for the comment.
        Assert.Equal(
            "x switch\n{\n"
                + "    Kind.Held when "
                + "AVeryLongIdentifierNameForTheFirstOperandOfThisComparison "
                + "== /* the depot's */ "
                + "AnotherVeryLongIdentifierNameForTheSecondOperand => 7,\n"
                + "    _ => 0\n}",
            Render(
                "x switch { Kind.Held when "
                    + "AVeryLongIdentifierNameForTheFirstOperandOfThisComparison"
                    + " == /* the depot's */ "
                    + "AnotherVeryLongIdentifierNameForTheSecondOperand "
                    + "=> 7, _ => 0 }"));
    }

    [Fact]
    public void A_Deeper_Comparison_Starts_Below_The_Pattern_And_Breaks()
    {
        // One operand is a call, so the condition is no pair: `when` starts the next line
        // and the comparison breaks from there, the call stepping from its operator line.
        Assert.Equal(
            "x switch\n{\n    ShipmentState.Delayed\n"
                + "        when shipment.EstimatedArrival\n"
                + "            < today\n"
                + "                .AddDays(\n"
                + "                    -3)\n"
                + "        => 1,\n    _ => 0\n}",
            Render(
                "x switch { ShipmentState.Delayed when shipment.EstimatedArrival < today.AddDays(-3) => 1, _ => 0 }"));
    }

    [Fact]
    public void A_Logical_Condition_Starts_Below_The_Pattern_With_Its_Operators_One_Level_Deeper()
    {
        // The `<` chain is the first operand of `&&`, so its operator line shares the
        // `&&` level; the pair `shipment.Priority > 2` stays whole.
        Assert.Equal(
            "x switch\n{\n    ShipmentState.Delayed\n"
                + "        when shipment.EstimatedArrivalAtTheDepot\n"
                + "            < today\n"
                + "                .AddDays(\n"
                + "                    -3)\n"
                + "            && shipment.Priority > 2\n"
                + "        => 1,\n    _ => 0\n"
                + "}",
            Render(
                "x switch { ShipmentState.Delayed when "
                    + "shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3) && "
                    + "shipment.Priority > 2 => 1, _ => 0 }"));
    }

    [Fact]
    public void A_Logical_Pair_Condition_Stays_On_The_Pattern_Line()
    {
        Assert.Equal(
            "x switch\n{\n    1 when b && c => 10,\n    _ => 0\n}",
            Render(
                "x switch { 1 when b && c => 10, _ => 0 }"));
    }

    [Theory]
    [InlineData(
        "x switch { 1 => a && b && c, _ => false }",
        "x switch\n{\n    1 => a\n        && b\n        && c,\n    _ => false\n}")]
    [InlineData(
        "x switch { 1 => a || b || c, _ => false }",
        "x switch\n{\n    1 => a\n        || b\n        || c,\n    _ => false\n}")]
    [InlineData(
        "x switch { 1 => a || b > 0, _ => false }",
        "x switch\n{\n    1 => a\n        || b > 0,\n    _ => false\n}")]
    public void A_Logical_Result_Breaks_From_The_Arrow_Line(
        string source,
        string expected)
    {
        // The first operand stays after the arrow and the chain's operator lines go one
        // level in from the arm's line, as a `return` value's do.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            expected,
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void A_Pair_Result_Opening_A_Collection_Indents_The_Bracket_From_The_Arm_Line()
    {
        Assert.Equal(
            "x switch\n{\n    1 => o.Tags ==\n        [\n            1\n        ],\n    _ => false\n}",
            Render(
                "x switch { 1 => o.Tags == [1], _ => false }"));
    }

    [Fact]
    public void A_Pair_Result_Stays_Whole_However_Long()
    {
        // The result starts after the arrow as a `return` value does; a pair is whole at
        // any width (spec § 3).
        Assert.Equal(
            "x switch\n{\n"
                + "    SomeLongPatternValue => "
                + "AnotherQuiteLongResultValue"
                + " + \" with text that runs the line long\"\n}",
            Render(
                "x switch { SomeLongPatternValue => "
                    + "AnotherQuiteLongResultValue + \" "
                    + "with text that runs the line long\" }"));
    }

    [Fact]
    public void A_Positional_Pattern_Chops_And_Keeps_The_Result_On_Its_Last_Line()
    {
        // Two or more items chop however short the line (spec § 3); a result that breaks
        // steps from the pattern's last line.
        Assert.Equal(
            "x switch\n{\n    (\n        1,\n        2) => Result.Declined,\n"
                + "    Point(\n        3,\n        4) => Make(\n"
                + "            5,\n            6)\n}",
            Render(
                "x switch { (1, 2) => Result.Declined, Point(3, 4) => Make(5, 6) }"));
    }

    [Fact]
    public void A_Result_That_Fits_Stays_On_The_Arm_Line_Even_With_A_Long_Comment_After_It()
    {
        Assert.Equal(
            "x switch\n{\n"
                + "    1 => 2, // a note that runs this "
                + "line well past the width of eighty\n"
                + "    _ => 0\n}",
            Render(
                "x switch { 1 => 2, // a note that runs "
                    + "this line well past the width of eighty\n"
                    + "_ => 0 }"));
    }

    [Fact]
    public void A_When_Clause_After_A_Broken_Pattern_Takes_Its_Own_Line_One_Level_In_From_The_Pattern()
    {
        // The same rule a case label follows (spec § 3): the clause's line is indented from
        // the arm's first line, not from the pattern's last.
        Assert.Equal(
            "x switch\n{\n    ShipmentState.Delayed\n"
                + "        or ShipmentState.Lost\n"
                + "        or ShipmentState.ReturnedToSender\n"
                + "        when shipment\n"
                + "            .IsOverdueSince(\n"
                + "                today)\n"
                + "        => 3,\n"
                + "    _ => 0\n}",
            Render(
                "x switch { ShipmentState.Delayed or ShipmentState.Lost or "
                    + "ShipmentState.ReturnedToSender when "
                    + "shipment.IsOverdueSince(today) => 3, _ => 0 }"));
    }

    [Fact]
    public void A_Pair_When_Clause_After_A_Chopped_Positional_Pattern_Takes_Its_Own_Line()
    {
        Assert.Equal(
            "x switch\n{\n    Point(\n        5,\n        6) r\n        when r.Ok\n        => \"ready\",\n    _ => \"other\"\n}",
            Render(
                "x switch { Point(5, 6) r when r.Ok => \"ready\", _ => \"other\" }"));
    }

    [Fact]
    public void An_Atom_Or_Pair_Condition_Stays_On_The_Pattern_Line()
    {
        Assert.Equal(
            "x switch\n{\n    Kind.Ready when ready => 1,\n    int v when v > 0 => 2,\n    1 => a || b,\n    _ => 0\n}",
            Render(
                "x switch { Kind.Ready when ready => 1, int v when v > 0 => 2, 1 => a || b, _ => 0 }"));
    }

    [Fact]
    public void An_Atom_Result_Follows_The_Arrow_However_Long()
    {
        // An atom has no part to break at, so the result stays on the arrow's line whatever
        // the width (spec § 3).
        Assert.Equal(
            "x switch\n{\n"
                + "    ShipmentState.Lost\n        when shipment\n"
                + "            .IsOverdue(\n                today)\n"
                + "        => "
                + "Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow,\n"
                + "    _ => 0\n}",
            Render(
                "x switch { ShipmentState.Lost when "
                    + "shipment.IsOverdue(today) => "
                    + "Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow, "
                    + "_ => 0 }"));
    }

    private string Render(
        string switchExpression)
        => _renderer
            .Render(
                SwitchExpressionVisitor.Build(
                    (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                        switchExpression)));

    [Fact]
    public void Authored_Trailing_Comma_Is_Preserved()
    {
        // When the author wrote `..., _ => 0,}` we keep the comma after the
        // last arm — this is the shape Plan 3 will produce.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                "x switch { 1 => 10, _ => 0, }");

        Assert.Equal(
            "x switch\n{\n    1 => 10,\n    _ => 0,\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void Empty_Switch_Expression_Renders_Empty_Brace_Block()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                """x switch { }""");

        Assert.Equal(
            "x switch\n{\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void Single_Arm_With_Simple_Result_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                """x switch { 1 => 2 }""");

        Assert.Equal(
            "x switch\n{\n    1 => 2\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void Three_Arms_Each_On_Own_Line_Without_Authored_Trailing_Comma()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                "x switch { 1 => 10, 2 => 20, _ => 0 }");

        Assert.Equal(
            "x switch\n{\n    1 => 10,\n    2 => 20,\n    _ => 0\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void Throw_Expression_In_Arm_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                "x switch { _ => throw new InvalidOperationException() }");

        Assert.Equal(
            "x switch\n{\n    _ => throw new InvalidOperationException()\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }

    [Fact]
    public void When_Clause_Renders_On_Pattern_Line_With_Inline_Result()
    {
        // The when filter sits on the pattern line before `=>`; only the result
        // expression wraps below.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                "x switch { > 0 when y > 0 => 1, _ => 0 }");

        Assert.Equal(
            "x switch\n{\n    > 0 when y > 0 => 1,\n    _ => 0\n}",
            _renderer
                .Render(
                    SwitchExpressionVisitor.Build(
                        switchExpressionSyntax)));
    }
}
