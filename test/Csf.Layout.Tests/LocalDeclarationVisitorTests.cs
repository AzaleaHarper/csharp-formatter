using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
    public void A_Comment_Between_The_Type_And_The_Name_Keeps_The_Initializer()
    {
        // The pieces do not give back the header's text, so the header stays as written,
        // its `=` line after it.
        Assert
            .Contains(
                "        OrchardHarvestPredictionComposite /* kind */ expectedOrchardHarvestPredictionComposite\n            = Create();\n",
                Render(
                    "public class C { public void M() { OrchardHarvestPredictionComposite /* kind */ expectedOrchardHarvestPredictionComposite = Create(); } }"));
    }

    // Her ruling 2026-12-13: "Locals with long names yes, that = should be indented to the
    // right more for the name": a local too long for its type and name on one line puts the
    // name below the type, as a field does, and its `=` one level deeper than the name.
    [Theory]
    [InlineData(
        "an initializer",
        "OrchardHarvestPredictionComposite expectedOrchardHarvestPredictionComposite = Create();",
        "        OrchardHarvestPredictionComposite\n            expectedOrchardHarvestPredictionComposite\n                = Create();\n")]
    [InlineData(
        "no initializer",
        "OrchardHarvestPredictionComposite expectedOrchardHarvestPredictionComposite;",
        "        OrchardHarvestPredictionComposite\n            expectedOrchardHarvestPredictionComposite;\n")]
    [InlineData(
        "a using declaration",
        "using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext> benchmarkRunner = Create();",
        "        using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext>\n            benchmarkRunner\n                = Create();\n")]
    [InlineData(
        "an awaited using declaration",
        "await using GreenhouseClimateBenchmarkRunner<GerminationContext> benchmarkRunner = Create();",
        "        await using GreenhouseClimateBenchmarkRunner<GerminationContext>\n            benchmarkRunner\n                = Create();\n")]
    [InlineData(
        "a constant",
        "const OrchardHarvestPredictionCompositeKind expectedOrchardHarvestPredictionKind = OrchardHarvestPredictionCompositeKind.Real;",
        "        const OrchardHarvestPredictionCompositeKind\n            expectedOrchardHarvestPredictionKind\n                = OrchardHarvestPredictionCompositeKind.Real;\n")]
    [InlineData(
        "a type too long by itself",
        "IReadOnlyDictionary<CustomerStateDefinitionKey, IReadOnlyList<CustomerStateValue>> statesByKey = Create();",
        "        IReadOnlyDictionary<\n            CustomerStateDefinitionKey,\n            IReadOnlyList<CustomerStateValue>>\n                statesByKey\n                    = Create();\n")]
    public void A_Long_Local_Puts_Its_Name_Below_The_Type_And_Its_Equals_Deeper(
        string because,
        string statement,
        string expected)
        => Assert
            .True(
                Render(
                    "public class C { public async Task M() { "
                        + statement
                        + " } }")
                    .Contains(
                        expected),
                because);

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
    public void Several_Declarators_Keep_Their_Text()
    {
        // A statement of several declarators is split before layout unless a repo turns that
        // rewrite off; then the pieces of its first declarator never give it back, so it stays
        // as written, past 80 or not, and no name moves away from its siblings.
        var local
            = CSharpSyntaxTree
                .ParseText(
                    "class C { void M() { OrchardHarvestPredictionContainer firstOrchardHarvestPrediction, secondOrchardHarvest; } }")
                .GetRoot()
                .DescendantNodes()
                .OfType<LocalDeclarationStatementSyntax>()
                .Single();

        Assert
            .Equal(
                "OrchardHarvestPredictionContainer firstOrchardHarvestPrediction, secondOrchardHarvest;",
                Assert
                    .IsType<DocText>(
                        LocalDeclarationVisitor
                            .Build(
                                local))
                    .Value);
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

    [Fact]
    public void Var_Keeps_The_Name_On_Its_Line()
    {
        // Below `var` the name would start where it starts beside it: moving gains nothing.
        string name
            = new(
                'x',
                70);

        Assert
            .Contains(
                $"        var {name}\n            = Create();\n",
                Render(
                    $"public class C {{ public void M() {{ var {name} = Create(); }} }}"));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));
}
