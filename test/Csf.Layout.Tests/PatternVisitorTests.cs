using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="PatternVisitor"/>. Spec § 3 — recursive patterns with
/// ≥ 1 sub-property chop_always; everything else (constants, types, relational,
/// <c>and</c>/<c>or</c>/<c>not</c>, list, var, declaration, discard) renders inline.
/// Plan 2 / Task 18.
/// </summary>
public class PatternVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("> 0 and < 10")]
    [InlineData("1 or 2")]
    [InlineData("int or long")]
    [InlineData("not null and not 0")]
    public void A_Pair_Of_Atom_Patterns_Stays_Whole(
        string pattern)
    {
        // Two atom patterns joined by one combinator are a pair (spec § 3), as two atoms
        // joined by `&&` are.
        Assert.Equal(
            pattern,
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            pattern))));
    }

    [Fact]
    public void A_Pair_On_The_Right_Stays_Whole_On_Its_Combinator_Line()
    {
        // `and` binds tighter than `or`: `1 or > 5 and < 10` is `1 or (> 5 and < 10)`, a
        // chain of two whose right operand has parts; the pair inside it stays whole.
        Assert.Equal(
            "1\n    or > 5 and < 10",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            "1 or > 5 and < 10"))));
    }

    [Theory]
    [InlineData("Point(1)")]
    [InlineData("Point(1) p")]
    [InlineData("Point(1) { }")]
    [InlineData("{ } x")]
    [InlineData("Foo { } f")]
    public void A_Pattern_With_No_Items_To_Chop_Stays_Inline(
        string pattern)
    {
        Assert.Equal(
            pattern,
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            pattern))));
    }

    [Theory]
    [InlineData(
        "(1, 2)",
        "(\n    1,\n    2)")]
    [InlineData(
        "Point(1, 2) p",
        "Point(\n    1,\n    2) p")]
    [InlineData(
        "Point(1, 2) { }",
        "Point(\n    1,\n    2) { }")]
    [InlineData(
        "((1, 2), 3)",
        "(\n    (\n        1,\n        2),\n    3)")]
    [InlineData(
        "Point(1, 2) { X: 3 }",
        "Point(\n    1,\n    2)\n{\n    X: 3\n}")]
    public void A_Positional_Pattern_Of_Two_Or_More_Items_Chops(
        string pattern,
        string expected)
    {
        Assert.Equal(
            expected,
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            pattern))));
    }

    [Fact]
    public void A_Property_Pattern_Holding_A_Line_Comment_Is_Known_To_Chop()
    {
        Assert.True(
            PatternVisitor.HoldsALineComment(
                ParsePattern(
                    "{ Length: 1, // one\n Rank: 2 }")));

        Assert.False(
            PatternVisitor.HoldsALineComment(
                ParsePattern(
                    "{ Length: 1, /* one */ Rank: 2 }")));

        Assert.False(
            PatternVisitor.HoldsALineComment(
                ParsePattern(
                    "{ Length: 1, Rank: 2 }")));
    }

    [Fact]
    public void A_Property_Pattern_Keeps_A_Comment_After_Its_Last_Subpattern_And_Above_One()
    {
        var patternSyntax
            = ParsePattern(
                "{\n // above\n Length: 1,\n Rank: 2, // two\n }");

        Assert.Equal(
            "\n{\n    // above\n    Length: 1,\n    Rank: 2, // two\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void A_Property_Pattern_Keeps_A_Line_Comment_After_A_Separator()
    {
        // Audit L5 (2026-12-13): the comment was lost in the chopped form, so the file was
        // refused; in an expression body the flat text put `Rank` on a nine-space
        // continuation. The comment rides on its subpattern's line, after the comma.
        var patternSyntax
            = ParsePattern(
                "{ Length: 1, // one\n Rank: 2 }");

        Assert.Equal(
            "\n{\n    Length: 1, // one\n    Rank: 2\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Combinator_Chain_Shares_One_Level()
    {
        // `1 or 2 or 3` parses as `(1 or 2) or 3`: the left operand belongs to the
        // same chain, so every combinator line sits at the same one level.
        var patternSyntax
            = ParsePattern(
                "1 or 2 or 3");

        Assert.Equal(
            "1\n    or 2\n    or 3",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Combinators_Sit_At_The_Continuation_Indent()
    {
        // On a line already one level in (a statement's `=` line, a header's parentheses)
        // the combinators share that line's level (0) like a chain's operator lines; a
        // tighter combinator on the right still indents from its own line.
        Assert.Equal(
            "1\nor 2\nor 3",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            "1 or 2 or 3"),
                        continuationIndent: 0)));

        Assert.Equal(
            "1\nor > 5\n    and < 10\n    and not 7",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            "1 or > 5 and < 10 and not 7"),
                        continuationIndent: 0)));

        Assert.Equal(
            "not (1\nor 2\nor 3)",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        ParsePattern(
                            "not (1 or 2 or 3)"),
                        continuationIndent: 0)));
    }

    [Fact]
    public void Constant_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "42");

        Assert.Equal(
            "42",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Declaration_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "string s");

        Assert.Equal(
            "string s",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Discard_Pattern_Renders_Inline()
    {
        // `_` parses as a pattern only inside a switch arm, not bare in `x is _`
        // (Roslyn rejects `is _` at the syntax level). We pull it out of a switch
        // expression to get a real DiscardPatternSyntax.
        var patternSyntax
            = ParseSwitchArmPattern(
                "_");

        Assert.Equal(
            "_",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Empty_List_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "[]");

        Assert.Equal(
            "[]",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Theory]
    [InlineData(
        "{ X: 1 }",
        true)]
    [InlineData(
        "Point { X: 1 } p",
        true)]
    [InlineData(
        "Point(1, 2) { X: 1 }",
        true)]
    [InlineData(
        "not { X: 1 }",
        true)]
    [InlineData(
        "({ X: 1 })",
        true)]
    [InlineData(
        "{ X: 1 } or null",
        true)]
    [InlineData(
        "null or { X: 1 }",
        false)]
    [InlineData(
        "Point(1, 2)",
        false)]
    [InlineData(
        "[1, 2]",
        false)]
    [InlineData(
        "Point { }",
        false)]
    public void Has_A_Property_Block_When_A_Property_Pattern_With_Items_Leads(
        string pattern,
        bool expected)
        => Assert.Equal(
            expected,
            PatternVisitor.HasAPropertyBlock(
                ParsePattern(
                    pattern)));

    [Fact]
    public void List_Pattern_After_Is_Opens_Its_Bracket_On_The_Next_Line()
    {
        // After `is` the list opens `[` below, as a collection expression does after `=`
        // (spec § 3).
        var patternSyntax
            = ParsePattern(
                "[1, 2, ..]");

        Assert.Equal(
            "\n[\n    1,\n    2,\n    ..\n]",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void List_Pattern_Chops_One_Element_Per_Line()
    {
        // Where the pattern starts its line (an arm) `[` stays on that line and `]` closes
        // at its column (spec § 3).
        var patternSyntax
            = ParseSwitchArmPattern(
                "[1, 2, ..]");

        Assert.Equal(
            "[\n    1,\n    2,\n    ..\n]",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Parenthesized_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "(> 0)");

        Assert.Equal(
            "(> 0)",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_Authored_Trailing_Comma_Is_Preserved()
    {
        // When the author writes `{ X: 1, }` we keep the trailing comma — this
        // is the shape Plan 3's "Add trailing comma" rewriter will produce.
        var patternSyntax
            = ParsePattern(
                "{ X: 1, }");

        Assert.Equal(
            "\n{\n    X: 1,\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_Empty_Properties_Renders_Inline()
    {
        // `Type { }` with no properties: inline form via NormalizeWhitespace.
        var patternSyntax
            = ParsePattern(
                "Foo { }");

        Assert.Equal(
            "Foo { }",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_Single_Property_Chops_Without_Trailing_Comma()
    {
        // Spec § 3: ≥ 1 sub-property → chop_always. Author wrote no trailing
        // comma → Plan 2 preserves that choice.
        var patternSyntax
            = ParsePattern(
                "{ X: 1 }");

        Assert.Equal(
            "\n{\n    X: 1\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_With_Multiple_Properties_Chops_Without_Trailing_Comma()
    {
        var patternSyntax
            = ParsePattern(
                "{ X: 1, Y: 2 }");

        Assert.Equal(
            "\n{\n    X: 1,\n    Y: 2\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_With_Type_And_Properties_Chops()
    {
        var patternSyntax
            = ParsePattern(
                "Foo { X: 1 }");

        Assert.Equal(
            "Foo\n{\n    X: 1\n}",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Relational_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "> 0");

        Assert.Equal(
            "> 0",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Tighter_Combinator_On_The_Right_Indents_From_Its_Own_Line()
    {
        // `and` binds tighter than `or`: `1 or > 5 and < 10 and not 7` is
        // `1 or (> 5 and < 10 and not 7)`, so the `and` lines are one level deeper than the
        // `or` line they continue.
        var patternSyntax
            = ParsePattern(
                "1 or > 5 and < 10 and not 7");

        Assert.Equal(
            "1\n    or > 5\n        and < 10\n        and not 7",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Type_Pattern_Renders_Inline()
    {
        // Bare `string` in `x is string` parses as DeclarationPattern; the standalone
        // type-pattern form (no designator) only surfaces inside switch arms.
        var patternSyntax
            = ParseSwitchArmPattern(
                "string");

        Assert.Equal(
            "string",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    private static PatternSyntax ParseSwitchArmPattern(
        string source)
    {
        // Bare type patterns (`string`) and the discard pattern (`_`) only parse
        // in switch-arm position; in `x is <p>` Roslyn coerces them into
        // DeclarationPattern / VarPattern. The first arm of a synthetic switch
        // expression gives us the canonical pattern node.
        var switchExpressionSyntax
            = (SwitchExpressionSyntax)SyntaxFactory.ParseExpression(
                $"x switch {{ {source} => 0 }}");

        return switchExpressionSyntax
            .Arms[0]
            .Pattern;
    }

    [Fact]
    public void Unary_Not_Pattern_Renders_Inline_With_Space()
    {
        var patternSyntax
            = ParsePattern(
                "not null");

        Assert.Equal(
            "not null",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    [Fact]
    public void Var_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "var x");

        Assert.Equal(
            "var x",
            _renderer
                .Render(
                    PatternVisitor.Build(
                        patternSyntax)));
    }

    private static PatternSyntax ParsePattern(
        string source)
    {
        // `x is <pattern>` is the simplest way to coerce Roslyn into parsing a
        // pattern in isolation; we extract the pattern from the resulting
        // IsPatternExpressionSyntax. Some patterns (bare type, discard) only
        // parse in switch-arm position — see ParseSwitchArmPattern.
        var isPatternExpressionSyntax
            = (IsPatternExpressionSyntax)SyntaxFactory.ParseExpression(
                $"x is {source}");

        return isPatternExpressionSyntax.Pattern;
    }
}
