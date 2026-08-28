using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.LocalDeclarationVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.9 (canonical spacing).
/// Plan 2 preserves the author's <c>var</c>/explicit-type choice; Plan 3/4 add the
/// rewriter.
/// </summary>
public class LocalDeclarationVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Collection_Expression_Initializer_Renders_Block_Form()
    {
        // A collection-expression initializer value renders block form: the `=`
        // stays inline on the declaration line, `[` and `]` each take their own
        // line aligned with the statement, elements one level deeper.
        var source
            = "public class C { public void M() { int[] x = [1, 2, 3]; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        int[] x =\n        [\n            1,\n            2,\n            3\n        ];\n    }\n}\n",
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

    [Fact]
    public void Comment_Before_Equals_Initializer_Is_Preserved()
    {
        // Issue #238: an own-line comment parked in the `=` token's leading trivia was
        // dropped — the round-trip guard rejected the lost comment and kept the file as-is.
        // It must render on its own line between the declarator and the `= value` line.
        var source
            = "public class C { public void M() { var x\n // note\n = 1; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            // note\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Const_Local_Modifier_Is_Preserved()
    {
        // The `=` of a local declaration always breaks onto its own continuation line.
        var source
            = "public class C { public void M() { const int X = 1; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        const int X\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Declaration_Without_Initializer_Is_Preserved()
    {
        var source
            = "public class C { public void M() { int x; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        int x;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Explicit_Type_Is_Preserved()
    {
        // The author wrote `int`, not `var` — the formatter must not rewrite it.
        var source
            = "public class C { public void M() { int x = 0; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        int x\n            = 0;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Multiple_Declarators_Are_Split_Into_One_Statement_Each()
    {
        // Plan 4 / Task 24d: SplitVariableDeclarationRewriter splits a multi-variable
        // local declaration into one statement per variable, preserving source order.
        // Plan 4 Task 24i: the resulting statements breathe — a blank separates them.
        var source
            = "public class C { public void M() { int a, b; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        int a;\n\n        int b;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Var_Is_Preserved()
    {
        // The `=` of a local declaration always breaks onto its own continuation line.
        var source
            = "public class C { public void M() { var x = 1; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }
}
