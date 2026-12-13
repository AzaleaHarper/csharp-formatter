using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="SwitchExpressionVisitor"/>. Spec § 4.3 — every arm on its own
/// line. Plan 4 / Task 24h: the arm's <c>=&gt;</c> wraps the result onto a new line at
/// +1 indent iff the result wraps under the unified rule; a non-chaining result renders
/// inline (<c>0 =&gt; 100</c>). Trailing comma after the last arm follows the author's
/// choice (Plan 3's "Add trailing comma" rewriter normalizes the input shape).
/// </summary>
public class SwitchExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Compound_Condition_Whose_First_Operand_Does_Not_Fit_Moves_With_Its_Operators()
    {
        Assert
            .Equal(
                "x switch\n{\n    ShipmentState.Delayed\n"
                    + "        when shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3)\n"
                    + "            && shipment.Priority > 2 => 1,\n    _ => 0\n"
                    + "}",
                Render(
                    "x switch { ShipmentState.Delayed when "
                        + "shipment.EstimatedArrivalAtTheDepot "
                        + "< today.AddDays(-3) && "
                        + "shipment.Priority > 2 => 1, _ => 0 }"));
    }

    private string Render(
        string switchExpression)
        => _renderer
            .Render(
                SwitchExpressionVisitor
                    .Build(
                        (SwitchExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                switchExpression)));

    [Fact]
    public void A_Condition_Holding_A_Comment_Keeps_The_Chop_That_Carries_The_Comment()
    {
        // The flat text cannot carry a comment-labelled argument, so the condition chops as the
        // visitors chop it, short as it is.
        Assert
            .Equal(
                "x switch\n{\n    1 when Check(\n        /* strict: */ true) => 1,\n    _ => 0\n}",
                Render(
                    "x switch { 1 when Check(/* strict: */ true) => 1, _ => 0 }"));
    }

    [Fact]
    public void A_Condition_Holding_A_Comment_Too_Long_For_Any_Line_Stays_One_Text()
    {
        // The condition does not wrap, so nothing chops it by its shape, and a comment inside it
        // keeps it one text even where no placement fits: the result alone goes below.
        Assert
            .Equal(
                "x switch\n{\n    Kind.Held when AVeryLongIdentifierNameForTheFirstOperandOfThisComparison"
                    + " == /* the depot's */ AnotherVeryLongIdentifierNameForTheSecondOperand =>\n        7,\n"
                    + "    _ => 0\n}",
                Render(
                    "x switch { Kind.Held when AVeryLongIdentifierNameForTheFirstOperandOfThisComparison"
                        + " == /* the depot's */ AnotherVeryLongIdentifierNameForTheSecondOperand => 7, _ => 0 }"));
    }

    [Fact]
    public void A_Condition_Too_Long_Even_For_A_Line_Of_Its_Own_Breaks_On_The_Pattern_Line()
    {
        // Moving `when` would gain nothing: the condition breaks either way.
        Assert
            .Equal(
                "x switch\n{\n    ShipmentState.Held when shipment\n"
                    + "        .IsOverdueSinceTheLastCarrierScanWasRecordedAtTheDepot(\n"
                    + "            today,\n            shipment.Depot) => 4,\n"
                    + "    _ => 0\n}",
                Render(
                    "x switch { ShipmentState.Held when shipment.IsOverdueSinceTheLastCarrierScanWasRecordedAtTheDepot("
                        + "today, shipment.Depot) => 4, _ => 0 }"));
    }

    [Fact]
    public void A_Long_Result_After_A_Clause_That_Fits_Goes_Below_With_When_On_The_Pattern_Line()
    {
        // The result fits after neither line, so `when` keeps the pattern's line, the shorter
        // layout, and only the result moves.
        Assert
            .Equal(
                "x switch\n{\n"
                    + "    ShipmentState.Lost when "
                    + "shipment.IsOverdue(today) =>\n"
                    + "        Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow,\n    _ => 0\n}",
                Render(
                    "x switch { ShipmentState.Lost when "
                        + "shipment.IsOverdue(today) => "
                        + "Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow, _ => 0 }"));
    }

    [Fact]
    public void A_Long_Result_After_A_Clause_Too_Long_For_The_Pattern_Line_Goes_Below_The_Moved_When()
    {
        Assert
            .Equal(
                "x switch\n{\n    ShipmentState.Delayed\n"
                    + "        when shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3) =>\n"
                    + "            Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow,\n    _ => 0\n}",
                Render(
                    "x switch { ShipmentState.Delayed when "
                        + "shipment.EstimatedArrivalAtTheDepot < "
                        + "today.AddDays(-3) => "
                        + "Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow, _ => 0 }"));
    }

    [Fact]
    public void A_Positional_Pattern_Too_Long_For_Its_Line_Chops_And_Keeps_The_Result()
    {
        Assert
            .Equal(
                "x switch\n{\n    (\n        Kind.StandardValidationKind,\n"
                    + "        Reason.DeclinedForSomeReason,\n"
                    + "        Flag.SomeOtherFlag) => Result.Declined\n}",
                Render(
                    """x switch { (Kind.StandardValidationKind, Reason.DeclinedForSomeReason, Flag.SomeOtherFlag)"""
                        + " => Result.Declined }"));
    }

    [Fact]
    public void A_Result_After_A_Chopped_Positional_Pattern_Goes_Below_Its_Last_Line()
    {
        // The result does not fit after `Flag.SomeOtherFlag) =>` either: it goes one level below
        // that line, not level with the subpatterns.
        Assert
            .Equal(
                "x switch\n{\n    (\n        Kind.StandardValidationKind,\n"
                    + "        Reason.DeclinedForSomeReason,\n"
                    + "        Flag.SomeOtherFlag) =>\n"
                    + "            Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow\n}",
                Render(
                    """x switch { (Kind.StandardValidationKind, Reason.DeclinedForSomeReason, Flag.SomeOtherFlag)"""
                        + " => Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow }"));
    }

    [Fact]
    public void A_Result_That_Fits_Stays_On_The_Arm_Line_Even_With_A_Long_Comment_After_It()
    {
        Assert
            .Equal(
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
    public void A_Result_Too_Long_For_The_Arm_Line_Goes_Below_The_Arrow()
    {
        // Flat, the arm line is 4 + 18 + 70 = 92 columns; below the arrow, one level in,
        // the result fits.
        Assert
            .Equal(
                "x switch\n{\n    SomeLongPatternValue =>\n        "
                    + "AnotherQuiteLongResultValue + \" "
                    + "with text that runs the line long\"\n}",
                Render(
                    "x switch { SomeLongPatternValue => "
                        + "AnotherQuiteLongResultValue + \" "
                        + "with text that runs the line long\" }"));
    }

    [Fact]
    public void A_Short_Compound_Condition_Stays_Chopped_On_The_Pattern_Line()
    {
        Assert
            .Equal(
                "x switch\n{\n    1 when b\n        && c => 10,\n    _ => 0\n}",
                Render(
                    "x switch { 1 when b && c => 10, _ => 0 }"));
    }

    [Fact]
    public void A_When_Clause_After_A_Chopped_Or_Pattern_Goes_One_Level_Below_Its_Last_Line()
    {
        Assert
            .Equal(
                "x switch\n{\n    ShipmentState.Delayed\n"
                    + "        or ShipmentState.Lost\n"
                    + "        or ShipmentState.ReturnedToSender\n"
                    + "            when shipment.IsOverdueSince(today) => 3,\n"
                    + "    _ => 0\n}",
                Render(
                    "x switch { ShipmentState.Delayed or ShipmentState.Lost or "
                        + "ShipmentState.ReturnedToSender when "
                        + "shipment.IsOverdueSince(today) => 3, _ => 0 }"));
    }

    // Her ruling 2026-12-13: an arm too long for its line breaks before `when`; the condition
    // lays out as an if condition's does, on one line while it fits.
    [Fact]
    public void A_When_Condition_That_Fits_Stays_On_One_Line()
    {
        Assert
            .Equal(
                "x switch\n{\n    Kind.Ready when item.Owner.Name.StartsWith(\"x\") => 1,\n    _ => 0\n}",
                Render(
                    """x switch { Kind.Ready when item.Owner.Name.StartsWith("x") => 1, _ => 0 }"""));
    }

    [Fact]
    public void An_Arm_Too_Long_For_Its_Line_Puts_When_On_The_Next_Line_With_Its_Result()
    {
        Assert
            .Equal(
                "x switch\n{\n    ShipmentState.Delayed\n"
                    + "        when shipment.EstimatedArrival "
                    + "< today.AddDays(-3) => 1,\n    _ => 0\n}",
                Render(
                    "x switch { ShipmentState.Delayed when shipment.EstimatedArrival < today.AddDays(-3) => 1, _ => 0 }"));
    }

    [Fact]
    public void Authored_Trailing_Comma_Is_Preserved()
    {
        // When the author wrote `..., _ => 0,}` we keep the comma after the
        // last arm — this is the shape Plan 3 will produce.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { 1 => 10, _ => 0, }");

        Assert
            .Equal(
                "x switch\n{\n    1 => 10,\n    _ => 0,\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Empty_Switch_Expression_Renders_Empty_Brace_Block()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x switch { }""");

        Assert
            .Equal(
                "x switch\n{\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Single_Arm_With_Simple_Result_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x switch { 1 => 2 }""");

        Assert
            .Equal(
                "x switch\n{\n    1 => 2\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Three_Arms_Each_On_Own_Line_Without_Authored_Trailing_Comma()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { 1 => 10, 2 => 20, _ => 0 }");

        Assert
            .Equal(
                "x switch\n{\n    1 => 10,\n    2 => 20,\n    _ => 0\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void Throw_Expression_In_Arm_Renders_Inline()
    {
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { _ => throw new InvalidOperationException() }");

        Assert
            .Equal(
                "x switch\n{\n    _ => throw new InvalidOperationException()\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Fact]
    public void When_Clause_Renders_On_Pattern_Line_With_Inline_Result()
    {
        // The when filter sits on the pattern line before `=>`; only the result
        // expression wraps below.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    "x switch { > 0 when y > 0 => 1, _ => 0 }");

        Assert
            .Equal(
                "x switch\n{\n    > 0 when y > 0 => 1,\n    _ => 0\n}",
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }

    [Theory]
    [InlineData(
        "x switch { 1 => a && b && c, _ => false }",
        "x switch\n{\n    1 =>\n        a\n        && b\n        && c,\n    _ => false\n}")]
    [InlineData(
        "x switch { 1 => a || b, _ => false }",
        "x switch\n{\n    1 =>\n        a\n        || b,\n    _ => false\n}")]
    public void Wrapping_Binary_Result_Starts_On_The_Next_Line_Without_A_Blank_Line(
        string source,
        string expected)
    {
        // Like a lambda's binary body (#297): the chain brings its own +1 indent and
        // leading hard line. Before 2026-12-12 the arm added another of each, so a blank
        // line followed `=>` and the chain sat two levels in.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        SwitchExpressionVisitor
                            .Build(
                                switchExpressionSyntax)));
    }
}
