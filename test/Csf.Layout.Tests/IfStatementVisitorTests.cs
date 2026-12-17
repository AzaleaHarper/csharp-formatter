using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="Visitors.IfStatementVisitor"/> through <see cref="CSharpDocBuilder.BuildFromSource"/>:
/// compound conditions (spec § 3), Allman braces with bare bodies braced upstream by
/// <c>BareEmbeddedStatementBraceRewriter</c> (§ 5), and a spot check of the blank before a block
/// statement (§ 8).
/// </summary>
public class IfStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Body_If_Is_Wrapped_In_Allman_Braces()
    {
        // BareEmbeddedStatementBraceRewriter braces the body upstream, so it renders as the braced form
        // does (spec § 5).
        var source
            = "public class C { public void M() { if (x) DoIt(); } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x)\n        {\n            DoIt();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Bare_Body_If_Spanning_Conditional_Directive_Renders_Without_Braces()
    {
        // A bare if-body split across #if/#else/#endif cannot be braced: the synthetic close brace would
        // land in a disabled branch and unbalance another configuration (CS1513). The rewriter leaves it
        // bare, so the visitor must render the bare body and keep the directive trivia.
        var source
            = """
            public class C
            {
                public void M()
                {
                    if (x)
            #if FOO
                        A();
            #else
                        B();
            #endif
                }
            }
            """;

        var output
            = Render(
                source);

        Assert.Contains(
            "if (x)",
            output);

        Assert.Contains(
            "#if FOO",
            output);

        Assert.Contains(
            "A();",
            output);

        Assert.Contains(
            "#else",
            output);

        Assert.Contains(
            "B();",
            output);

        Assert.Contains(
            "#endif",
            output);
    }

    [Fact]
    public void Compound_And_Pair_Stays_Whole()
    {
        // Spec § 3: two atoms joined by one operator are a pair, whichever the operator.
        var source
            = "public class C { public void M() { if (a && b) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a && b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Compound_Mixed_Precedence_Keeps_The_Pair_And_Breaks_The_Outer_Operator()
    {
        // `a && b || c` parses as `(a && b) || c`: the pair is the first operand and stays
        // whole; the outer chain has an operand with parts and breaks.
        var source
            = """public class C { public void M() { if (a && b || c) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a && b\n            || c)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Compound_Or_Three_Operands_Chops()
    {
        // Three-way `||` chain. Roslyn parses left-associatively as `((a||b)||c)`;
        // the visitor must walk the spine and emit three lines.
        var source
            = """public class C { public void M() { if (a || b || c) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a\n            || b\n            || c)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Else_If_Chain_Renders_Flat()
    {
        // `else if` is structurally `else { if (...) { ... } }` but the spec /
        // convention treats it as a single chain. The visitor recurses into the
        // nested IfStatementSyntax via the else branch.
        var source
            = """public class C { public void M() { if (a) { A(); } else if (b) { B(); } else { C(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a)\n        {\n            A();\n        }\n        else if (b)\n        {\n            B();\n        }\n        else\n        {\n            C();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void If_Else_Renders_Allman_With_Else_On_Own_Line()
    {
        // Spec § 5: `else` on its own line, not `} else {`.
        var source
            = """public class C { public void M() { if (x) { A(); } else { B(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x)\n        {\n            A();\n        }\n        else\n        {\n            B();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Nested_If_Inside_If_Body_Indents()
    {
        // A nested `if` inside the body of an outer `if` rides the +1 indent stacking
        // from BlockVisitor. No blank line in front of the inner `if` because it is
        // the FIRST statement of the body.
        var source
            = """public class C { public void M() { if (a) { if (b) { A(); } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a)\n        {\n            if (b)\n            {\n                A();\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Or_Pair_Stays_Whole()
    {
        var source
            = "public class C { public void M() { if (a || b) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a || b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Simple_If_With_Block_Body_Renders_Allman()
    {
        var source
            = "public class C { public void M() { if (x) { A(); } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x)\n        {\n            A();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Single_Operand_Condition_Stays_Flat()
    {
        // Non-compound condition (no top-level `&&`/`||`) renders inline. `x > 0` is
        // a `>` binary expression, NOT a logical one — does NOT trigger chop.
        var source
            = "public class C { public void M() { if (x > 0) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x > 0)\n        {\n        }\n    }\n}\n",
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
