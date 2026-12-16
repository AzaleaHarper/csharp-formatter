using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.BlockVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.5 (Allman braces),
/// § 4.8 (blank around control-transfer), § 4.9 (canonical spacing).
/// </summary>
public class BlockVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Comment_On_The_Open_Braces_Line_Stays_There()
        // `{ // note` is the brace's trailing trivia; it was dropped and the round-trip check
        // refused the file (found with audit L4, 2026-12-16).
        => Assert
            .Equal(
                "public class C\n{\n    public void M(\n        int x)\n    { // note\n        x++;\n    }\n}\n",
                Render(
                    "public class C { public void M(int x) { // note\n x++; } }"));

    [Fact]
    public void An_Empty_Body_Keeps_An_Inline_Comment_Between_Its_Braces()
        => Assert
            .Equal(
                "public class C\n{\n    public void M() { /* nothing yet */ }\n}\n",
                Render(
                    "public class C { public void M() { /* nothing yet */ } }"));

    [Fact]
    public void An_Empty_Body_With_A_Line_Comment_After_Its_Brace_Stays_Allman()
        => Assert
            .Equal(
                "public class C\n{\n    public void M()\n    { // note\n    }\n}\n",
                Render(
                    "public class C { public void M() { // note\n } }"));

    [Fact]
    public void Blank_Line_Inserted_After_Return_When_Statement_Follows()
    {
        // Spec § 4.8: blank line AFTER a control-transfer when something else follows
        // (in this case unreachable code, but the rule is mechanical).
        var source
            = """public class C { public int M() { return 0; var x = 1; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int M()\n    {\n        return 0;\n\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Before_If_Following_Local_Declaration()
    {
        // Spec § 4.8: blank line BEFORE block statements (if/while/for/...). The if
        // is the second statement of the body; the local declaration above it must
        // be separated by a single blank line.
        var source
            = """public class C { public void M() { var x = 1; if (x > 0) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        if (x > 0)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Before_Return()
    {
        // Spec § 4.8: blank line BEFORE a control-transfer statement.
        var source
            = """public class C { public int M() { var x = 1; return x; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int M()\n    {\n        var x\n            = 1;\n\n        return x;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Before_Switch_Following_Local_Declaration()
    {
        // Spec § 4.8: blank line BEFORE block statements — `switch` qualifies after
        // the Task 13 IsBlockStatement extension.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Before_While_Following_Local_Declaration()
    {
        // Spec § 4.8: blank line BEFORE block statements — `while` qualifies after
        // the Task 13 IsBlockStatement extension.
        var source
            = """public class C { public void M() { var x = 1; while (x > 0) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        while (x > 0)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Between_Each_Of_Three_Consecutive_Statements()
    {
        // Plan 4 Task 24i: a blank falls between every pair — never before the
        // first statement, never after the last.
        var source
            = """public class C { public void M() { NoArgs(); OneArg(1); ManyArgs(1, 2, 3); } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        NoArgs();\n\n        OneArg(\n            1);\n\n        ManyArgs(\n            1,\n            2,\n            3);\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Between_Two_Consecutive_Expression_Statements()
    {
        // Plan 4 Task 24i — "statements breathe": EVERY pair of consecutive
        // statements is separated by a blank line, including two plain expression
        // statements like A() and B().
        var source
            = "public class C { public void M() { A(); B(); } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        A();\n\n        B();\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Blank_Line_Inserted_Between_Two_Consecutive_If_Statements()
    {
        // Two block statements back-to-back: spec § 4.8 puts a blank before the
        // SECOND one (and any subsequent ones), regardless of what kind of statement
        // preceded it.
        var source
            = """public class C { public void M() { if (a) { } if (b) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        if (a)\n        {\n        }\n\n        if (b)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Empty_Function_Body_Collapses_To_One_Line()
    {
        // Plan 4 Task 24e rule 1: an empty method body collapses to ` { }`.
        var source
            = "public class C { public void M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void First_Statement_If_Has_No_Leading_Blank_Line()
    {
        // The blank-before rule applies BETWEEN statements; the first statement of
        // a block sits flush with the open brace.
        var source
            = "public class C { public void M() { if (x) { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        if (x)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Local_Function_With_Empty_Body_Collapses()
    {
        // A local function is a function-shaped statement; an EMPTY body collapses
        // to ` { }` on the header line (Plan 4 Task 24e rule 1). LocalFunction
        // PlacementRewriter has also moved the declaration ahead of its first use.
        var source
            = """public class C { public void M() { Helper(); void Helper() { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        void Helper() { }\n\n        Helper();\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_Block_Renders_With_Increased_Indent()
    {
        // A bare `{ }` inside a method body is itself a BlockSyntax — the visitor
        // recurses, doubling the indent.
        var source
            = "public class C { public void M() { { var x = 1; } } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        {\n            var x\n                = 1;\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Single_Expression_Statement_Renders_Indented()
    {
        var source
            = "public class C { public void M() { DoIt(); } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        DoIt();\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Three_Statements_With_Middle_Throw_Have_Blanks_On_Both_Sides()
    {
        // Throw is control-transfer too. The inserted blanks bracket it cleanly.
        var source
            = """public class C { public void M() { A(); throw new System.Exception(); B(); } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        A();\n\n        throw new System.Exception();\n\n        B();\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Trailing_Return_Has_No_Trailing_Blank_Line()
    {
        // The `}` follows immediately — no spurious blank between return and the brace.
        var source
            = "public class C { public int M() { return 0; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int M()\n    {\n        return 0;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Uncommon_Statement_Kind_Renders_With_Allman_Body()
    {
        // Plan 4 / Task 9: uncommon statement kinds (goto, labeled, checked/unchecked,
        // empty) are routed through UncommonStatementVisitor. `checked { ... }` renders
        // the keyword then an Allman-braced body.
        var source
            = """public class C { public void M() { checked { var x = 1; } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        checked\n        {\n            var x\n                = 1;\n        }\n    }\n}\n",
                Render(
                    source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));
}
