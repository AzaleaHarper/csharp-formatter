using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.LoopStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 3 (compound conditions in
/// <c>while</c>/<c>do</c> chop_always — same machinery as <c>if</c>, shared via
/// <c>ConditionDoc</c>), § 5 (Allman braces around all loop bodies; <c>do…while</c>
/// puts the trailing <c>while (cond);</c> on its own line after the closing brace),
/// § 8 (blank line before block statements — covered cross-cuttingly in
/// <c>BlockVisitor</c> tests, not here).
/// </summary>
public class LoopStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Body_While_Is_Wrapped_In_Allman_Braces()
    {
        // Spec § 5 mandates Allman braces. BareEmbeddedStatementBraceRewriter wraps
        // the single-statement body in a block; LoopStatementVisitor then renders it
        // identically to the explicitly-braced form.
        var source
            = "public class C { public void M() { while (x) DoIt(); } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n            DoIt();\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Do_While_Compound_Condition_Chops()
    {
        // Spec § 3 chop_always applies to do…while compound conditions too — same
        // machinery as if, shared via ConditionDoc.
        var source
            = """public class C { public void M() { do { } while (a && b); } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        do\n        {\n        }\n        while (a\n            && b);\n    }\n}\n",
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

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        do\n        {\n            Step();\n        }\n        while (HasMore);\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void ForEach_Header_Preserves_Interpolated_String_In_Collection()
    {
        // Regression: the header was built by NormalizeWhitespace-ing the whole
        // statement and truncating at the first `{`. An interpolated string in the
        // collection expression (`$"*{ext}"`) carries its own `{`, so the scan cut
        // the header mid-string — dropping `{ext}`, the closing quote, and the rest
        // of the argument list, producing uncompilable output.
        var source
            = """public class C { public void M() { foreach (var f in Find($"*{ext}", opt)) { A(f); } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        foreach (var f in Find(\n            $\"*{ext}\",\n            opt))\n        {\n            A(\n                f);\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void ForEach_Loop_Renders_Header_With_Allman_Body()
    {
        var source
            = """public class C { public void M() { foreach (var x in list) { A(x); } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        foreach (var x in list)\n        {\n            A(\n                x);\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void For_Loop_Chops_Header_Into_Three_Clauses()
    {
        // Plan 4 Task 24e rule 2: a for-header's three clauses each go on their own
        // line; the close paren glues to the incrementor and the body brace follows.
        // #303 ruling 3 (2026-08-27, refined same day): a TRIVIAL initializer
        // (`int i = 0` — literal/identifier atom) keeps its clause on one
        // line; only initializers with real right-hand sides split at `=`.
        var source
            = """public class C { public void M() { for (int i = 0; i < 10; i++) { A(); } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0;\n            i < 10;\n            i++)\n        {\n            A();\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void For_Loop_With_Empty_Body_Chops_Header_And_Keeps_Allman_Body()
    {
        // The for-header chops (rule 2); the empty loop body keeps the Allman
        // `{\n}` shape — rule 1's collapse covers method/ctor/local-function only.
        var source
            = """public class C { public void M() { for (int i = 0; i < 10; i++) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        for (\n            int i = 0;\n            i < 10;\n            i++)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_While_Inside_While_Indents()
    {
        // Two levels of while; each adds +1 indent for its body.
        var source
            = """public class C { public void M() { while (a) { while (b) { A(); } } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (a)\n        {\n            while (b)\n            {\n                A();\n            }\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void While_Compound_And_Two_Operands_Chops()
    {
        // Spec § 3 chop_always applies to while compound conditions too — same
        // machinery as if.
        var source
            = "public class C { public void M() { while (a && b) { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (a\n            && b)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void While_Compound_Or_Three_Operands_Chops()
    {
        var source
            = """public class C { public void M() { while (a || b || c) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (a\n            || b\n            || c)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void While_Simple_Condition_Renders_Allman()
    {
        // Simplest case: while with a single-statement block body.
        var source
            = "public class C { public void M() { while (x) { A(); } } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n            A();\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void While_With_Empty_Body_Renders_Allman()
    {
        var source
            = "public class C { public void M() { while (x) { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        while (x)\n        {\n        }\n    }\n}\n",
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
