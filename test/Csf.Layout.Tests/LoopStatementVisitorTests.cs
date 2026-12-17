using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.LoopStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>: loop conditions break as an <c>if</c>'s do
/// (spec § 3, shared via <c>ConditionDoc</c>), Allman bodies and <c>do…while</c>'s trailing
/// <c>while (cond);</c> below the brace (§ 5). The blank lines around a loop (§ 8) are
/// <c>BlockVisitor</c>'s and are tested there.
/// </summary>
public class LoopStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Body_While_Is_Wrapped_In_Allman_Braces()
    {
        // BareEmbeddedStatementBraceRewriter wraps the single-statement body in a block, so it
        // renders as the explicitly braced form does (spec § 5).
        var source
            = "public class C { public void M() { while (x) DoIt(); } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n            DoIt();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Do_While_Pair_Condition_Stays_Whole()
    {
        // The pair rule (spec § 3) applies to a do…while condition as to an if's: same
        // machinery, shared via ConditionDoc.
        var source
            = """public class C { public void M() { do { } while (a && b); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        do\n        {\n        }\n        while (a && b);\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Do_While_Renders_While_On_Own_Line_After_Closing_Brace()
    {
        // Spec § 5: the trailing `while (cond);` clause sits on its own line below
        // the do-body's closing brace.
        var source
            = """public class C { public void M() { do { Step(); } while (HasMore); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        do\n        {\n            Step();\n        }\n        while (HasMore);\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void ForEach_Header_Preserves_Interpolated_String_In_Collection()
    {
        // The interpolated string in the collection carries its own `{`: the header must not be
        // cut at the first `{` it holds, or `{ext}`, the closing quote and the rest of the
        // argument list are lost.
        var source
            = """public class C { public void M() { foreach (var f in Find($"*{ext}", opt)) { A(f); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        foreach (var f in Find(\n            $\"*{ext}\",\n            opt))\n        {\n            A(\n                f);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void ForEach_Loop_Renders_Header_With_Allman_Body()
    {
        var source
            = """public class C { public void M() { foreach (var x in list) { A(x); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        foreach (var x in list)\n        {\n            A(\n                x);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Clause_Holding_A_Comment_Between_Its_Items_Keeps_Its_Text()
    {
        var source
            = "public class C { public void M() { for (int i = 0, /* second */ j = n; i < j; i++) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0, /* second */ j = n;\n            i < j;\n            i++)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Clause_Of_Several_Items_Puts_Later_Ones_At_The_Same_Level()
    {
        var source
            = "public class C { public void M() { for (int i = 0, j = n; i < j; i++, j--) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0,\n            j = n;\n            i < j;\n            i++,\n            j--)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Initializer_Pair_And_Member_Stay_Beside_Equals()
    {
        var source
            = "public class C { public void M() { for (var i = n - 1; i >= 0; i--) { } for (var j = list.Count; j > 0; j--) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            var i = n - 1;\n            i >= 0;\n            i--)\n        {\n        }\n\n        for (\n            var j = list.Count;\n            j > 0;\n            j--)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Initializer_With_Parts_Splits_At_Equals()
    {
        var source
            = "public class C { public void M() { for (var i = Compute(n); i < n; i++) { } for (i = Compute(n); i < n; i++) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            var i\n                = Compute(\n                    n);\n            i < n;\n            i++)\n        {\n        }\n\n        for (\n            i\n                = Compute(\n                    n);\n            i < n;\n            i++)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Loop_Chops_Header_Into_Three_Clauses()
    {
        // Each clause takes a line of its own; an atom value stays beside `=` (spec § 3,
        // exception 5).
        var source
            = """public class C { public void M() { for (int i = 0; i < 10; i++) { A(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0;\n            i < 10;\n            i++)\n        {\n            A();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Loop_With_Empty_Body_Chops_Header_And_Keeps_Allman_Body()
    {
        // The for-header chops; the empty loop body keeps the Allman `{\n}` shape, as only a
        // method, constructor or local function body collapses to `{ }`.
        var source
            = """public class C { public void M() { for (int i = 0; i < 10; i++) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0;\n            i < 10;\n            i++)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_With_An_Empty_Clause_Writes_A_Bare_Semicolon_And_Hugs_The_Parenthesis()
    {
        var source
            = "public class C { public void M() { for (; i < n;) { } for (;; i++) { } for (i = 0;;) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (\n            ;\n            i < n;)\n        {\n        }\n\n        for (\n            ;\n            ;\n            i++)\n        {\n        }\n\n        for (\n            i = 0;\n            ;)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void For_Without_Clauses_Stays_Inline()
    {
        var source
            = "public class C { public void M() { for (;;) { Step(); } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        for (;;)\n        {\n            Step();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Nested_While_Inside_While_Indents()
    {
        var source
            = """public class C { public void M() { while (a) { while (b) { A(); } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (a)\n        {\n            while (b)\n            {\n                A();\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void While_Compound_Or_Three_Operands_Chops()
    {
        var source
            = """public class C { public void M() { while (a || b || c) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (a\n            || b\n            || c)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void While_Pair_Condition_Stays_Whole()
    {
        var source
            = "public class C { public void M() { while (a && b) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (a && b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void While_Simple_Condition_Renders_Allman()
    {
        var source
            = "public class C { public void M() { while (x) { A(); } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n            A();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void While_With_Empty_Body_Renders_Allman()
    {
        var source
            = "public class C { public void M() { while (x) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
