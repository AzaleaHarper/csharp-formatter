using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="PatternVisitor"/>. Spec § 4.3 — recursive patterns with
/// ≥ 1 sub-property chop_always; everything else (constants, types, relational,
/// <c>and</c>/<c>or</c>/<c>not</c>, list, var, declaration, discard) renders inline.
/// Plan 2 / Task 18.
/// </summary>
public class PatternVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Binary_And_Pattern_Wraps_Combinator_To_Continuation_Line()
    {
        // Plan 4 Task 24f gap 7: an `and` / `or` combinator wraps like a binary
        // operator — the combinator leads a continuation line.
        var patternSyntax
            = ParsePattern(
                "> 0 and < 10");

        Assert
            .Equal(
                "> 0\nand < 10",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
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
            = (IsPatternExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    $"x is {source}");

        return isPatternExpressionSyntax
            .Pattern;
    }

    [Fact]
    public void Binary_Or_Pattern_Wraps_Combinator_To_Continuation_Line()
    {
        var patternSyntax
            = ParsePattern(
                "1 or 2");

        Assert
            .Equal(
                "1\nor 2",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Constant_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "42");

        Assert
            .Equal(
                "42",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Declaration_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "string s");

        Assert
            .Equal(
                "string s",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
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

        Assert
            .Equal(
                "_",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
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
            = (SwitchExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    $"x switch {{ {source} => 0 }}");

        return switchExpressionSyntax
            .Arms[0]
            .Pattern;
    }

    [Fact]
    public void Empty_List_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "[]");

        Assert
            .Equal(
                "[]",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void List_Pattern_Chops_One_Element_Per_Line()
    {
        // Plan 4 Task 24e rule 3: a non-empty list pattern chops one element per
        // line, Allman-bracketed — `[` and `]` on their own lines.
        var patternSyntax
            = ParsePattern(
                "[1, 2, ..]");

        Assert
            .Equal(
                "[\n    1,\n    2,\n    ..\n]",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Parenthesized_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "(> 0)");

        Assert
            .Equal(
                "(> 0)",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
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

        Assert
            .Equal(
                "\n{\n    X: 1,\n}",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_Empty_Properties_Renders_Inline()
    {
        // `Type { }` with no properties: inline form via NormalizeWhitespace.
        var patternSyntax
            = ParsePattern(
                "Foo { }");

        Assert
            .Equal(
                "Foo { }",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_Single_Property_Chops_Without_Trailing_Comma()
    {
        // Spec § 4.3: ≥ 1 sub-property → chop_always. Author wrote no trailing
        // comma → Plan 2 preserves that choice.
        var patternSyntax
            = ParsePattern(
                "{ X: 1 }");

        Assert
            .Equal(
                "\n{\n    X: 1\n}",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_With_Multiple_Properties_Chops_Without_Trailing_Comma()
    {
        var patternSyntax
            = ParsePattern(
                "{ X: 1, Y: 2 }");

        Assert
            .Equal(
                "\n{\n    X: 1,\n    Y: 2\n}",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Recursive_Pattern_With_Type_And_Properties_Chops()
    {
        var patternSyntax
            = ParsePattern(
                "Foo { X: 1 }");

        Assert
            .Equal(
                "Foo\n{\n    X: 1\n}",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Relational_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "> 0");

        Assert
            .Equal(
                "> 0",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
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

        Assert
            .Equal(
                "string",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Unary_Not_Pattern_Renders_Inline_With_Space()
    {
        var patternSyntax
            = ParsePattern(
                "not null");

        Assert
            .Equal(
                "not null",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }

    [Fact]
    public void Var_Pattern_Renders_Inline()
    {
        var patternSyntax
            = ParsePattern(
                "var x");

        Assert
            .Equal(
                "var x",
                _renderer
                    .Render(
                        PatternVisitor
                            .Build(
                                patternSyntax)));
    }
}
