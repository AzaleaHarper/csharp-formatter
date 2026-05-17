using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.IfStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.3 (compound
/// <c>&amp;&amp;</c>/<c>||</c> conditions chop_always with operator at line start),
/// § 4.5 (Allman braces; bare-body <c>if (x) DoIt();</c> is braced upstream by
/// <c>BareEmbeddedStatementBraceRewriter</c>),
/// § 4.8 (blank line before block statements — covered cross-cuttingly in the
/// <c>BlockVisitor</c> tests, but spot-checked here).
/// </summary>
public class IfStatementVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Bare_Body_If_Is_Wrapped_In_Allman_Braces()
    {
        // Spec § 4.5 mandates Allman braces. BareEmbeddedStatementBraceRewriter wraps
        // the single-statement body in a block; IfStatementVisitor then renders it
        // identically to the explicitly-braced form.
        var source = "public class C { public void M() { if (x) DoIt(); } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x)\n        {\n            DoIt();\n        }\n    }\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                source));

    [Fact]
    public void Compound_And_Two_Operands_Chops()
    {
        // Spec § 4.3: chop_always at TWO operands already. `&&` sits at line start,
        // first operand stays on the `if (` line.
        var source = "public class C { public void M() { if (a && b) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a\n            && b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Compound_Mixed_Precedence_Chops_At_Top_Level_Only()
    {
        // `a && b || c` parses as `(a && b) || c` — top level is `||`, so we chop
        // into TWO operands: `a && b` (preserved as a single unit) and `c`. The
        // inner `&&` does NOT trigger nested chops; its operand is rendered via
        // NormalizeWhitespace.
        var source = """public class C { public void M() { if (a && b || c) { } } }""";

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
        var source = """public class C { public void M() { if (a || b || c) { } } }""";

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
        var source = """public class C { public void M() { if (a) { A(); } else if (b) { B(); } else { C(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a)\n        {\n            A();\n        }\n        else if (b)\n        {\n            B();\n        }\n        else\n        {\n            C();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void If_Else_Renders_Allman_With_Else_On_Own_Line()
    {
        // Spec § 4.5 Allman: `else` is on its own line above its body brace; NOT
        // K&R-style `} else {`.
        var source = """public class C { public void M() { if (x) { A(); } else { B(); } } }""";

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
        var source = """public class C { public void M() { if (a) { if (b) { A(); } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a)\n        {\n            if (b)\n            {\n                A();\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Or_Two_Operands_Chops()
    {
        // Same chop_always rule as `&&`, just with `||`.
        var source = "public class C { public void M() { if (a || b) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (a\n            || b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Simple_If_With_Block_Body_Renders_Allman()
    {
        // The simplest case: a single-statement block body.
        var source = "public class C { public void M() { if (x) { A(); } } }";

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
        var source = "public class C { public void M() { if (x > 0) { } } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        if (x > 0)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }
}
