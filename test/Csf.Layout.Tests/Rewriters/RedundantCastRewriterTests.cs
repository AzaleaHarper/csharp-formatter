using System.Collections.Frozen;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantCastRewriterTests
{
    [Fact]
    public void Folds_A_Redundant_Cast_Through_The_Pipeline_When_An_Earlier_Pass_Reparents_The_Tree_With_Extra_Tfm_Models()
    {
        // REGRESSION (multi-TFM crash). Drives the REAL semantic pipeline via
        // CSharpDocBuilder.Rewrite with a NON-EMPTY extraTfmModels list — the production
        // multi-TFM path. Two things hold in the bound file:
        //   (a) an EARLIER pass rewrites the tree: `var s = "x" + a + "y";` is rewritten by
        //       concat_to_interpolation (4th) into `$"x{a}y"`, re-parenting EVERY node — incl.
        //       the redundant cast — into a NEW syntax tree;
        //   (b) redundant_cast (9th) then folds `(int)a` (a is int → identity cast).
        // The extra TFM model is bound to the ORIGINAL (pre-rewrite) tree. Before the fix,
        // redundant_cast's fold called extraModel.GetTypeInfo(reparentedNode), which throws
        // ArgumentException "Syntax node is not within syntax tree" → in the real pipeline the
        // file would become FormatStatus.Errored and be left unwritten (a SILENT format failure
        // on exactly the multi-TFM projects the feature targets). After the fix the model is
        // rebound onto the node's current tree per query, so the cast folds correctly.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """class C { int M(int a) { var s = "x" + a + "y"; return (int)a; } }""",
                    path: "C.cs");

        var compilationUnitSyntax
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        // Primary AND extra models both bound to the SAME original tree (as AllModelsForTree
        // produces at parse time). The extra is a SEPARATE compilation referencing the same
        // tree — standing in for the file's model under a second TFM.
        var primaryModel
            = FileSetCompilation
                .Create(
                    [
                        syntaxTree
                    ])
                .GetSemanticModel(
                    syntaxTree);

        var extraModel
            = FileSetCompilation
                .Create(
                    [
                        syntaxTree
                    ])
                .GetSemanticModel(
                    syntaxTree);

        var output
            = CSharpDocBuilder
                .Rewrite(
                    compilationUnit: compilationUnitSyntax,
                    disabledRuleIds: FrozenSet<string>.Empty,
                    extraTfmModels: [
                        extraModel
                    ],
                    finalModel: out _,
                    model: primaryModel,
                    warnings: out _)
                .ToFullString();

        // concat_to_interpolation rewrote the concat …
        Assert
            .Contains(
                "$\"x{a}y\"",
                output);

        // … and redundant_cast folded the identity cast (no crash, file not Errored).
        Assert
            .Contains(
                "return a;",
                output);

        Assert
            .DoesNotContain(
                "(int)a",
                output);
    }

    [Fact]
    public void Keeps_A_Boxing_Cast()
    {
        // int → object boxes; removing it would change the expression's type.
        Assert
            .Contains(
                "(object)x",
                Rewrite(
                    "class C { object M(int x) { return (object)x; } }"));
    }

    [Fact]
    public void Keeps_A_Cast_Identity_Under_The_Newest_Tfm_But_Type_Changing_Under_An_Older_Tfm()
    {
        // Multi-TFM safety. The bound file (`C`) is compiled under two TFMs whose ONLY
        // difference is the referenced `Target.Get` return type:
        //   newest TFM: int Get()  — `(int)Target.Get()` is an IDENTITY cast (int→int);
        //   older  TFM: long Get() — `(int)Target.Get()` NARROWS (long→int), load-bearing.
        // Element 0 is the newest-TFM model (csf binds the newest resolvable TFM), so the
        // single-model behaviour would STRIP the cast. The fold over BOTH TFM models must KEEP it,
        // because it is a narrowing conversion under the older TFM — a net-new CS-error there if
        // dropped (mirrors a referenced BCL member whose type widened across TFMs).
        var output
            = RewriteMultiTfm(
                boundSource: "class C { int M() { return (int)Target.Get(); } }",
                newestTfmTargetSource: "class Target { public static int Get() => 0; }",
                olderTfmTargetSource: "class Target { public static long Get() => 0L; }");

        Assert
            .Contains(
                "(int)Target.Get()",
                output);
    }

    [Fact]
    public void Keeps_A_Cast_On_A_Default_Literal()
    {
        // (string)default — the cast is the ONLY thing giving the `default` literal a
        // target type; removing it strands the literal with no type (CS8716). The cast
        // is load-bearing, not redundant, even though the operand's reported type is string.
        Assert
            .Contains(
                "(string)default",
                Rewrite(
                    "class C { string M() { return (string)default; } }"));
    }

    [Fact]
    public void Keeps_A_Reference_Type_Identity_Cast_When_The_Project_Has_An_Approximate_Host_Fallback_Tfm()
    {
        // The host-fallback FLOOR, scoped to REFERENCE-type casts. Both TFM models AGREE
        // `(string)Target.Get()` is an identity cast (both reference `string Get()`), so the fold
        // alone would STRIP it. But the project has a host-fallback TFM (a netstandard2.0 modelled
        // against net11's annotated TPA, not its real facade) — reference-type cast-identity hinges
        // on the nullable annotation, which the approximate references mismodel, so csf cannot PROVE
        // identity under the unmodelable TFM. With the floor engaged the reference-type cast
        // SURVIVES: a kept-but-redundant cast is a safe false-negative; the stripped-but-narrowing
        // cast it prevents is a net-new build break under the real older TFM.
        var output
            = RewriteMultiTfm(
                boundSource: "class C { string M() { return (string)Target.Get(); } }",
                newestTfmTargetSource: "class Target { public static string Get() => string.Empty; }",
                olderTfmTargetSource: "class Target { public static string Get() => string.Empty; }",
                referencesAreApproximate: true);

        Assert
            .Contains(
                "(string)Target.Get()",
                output);
    }

    [Fact]
    public void Keeps_A_Widening_Cast()
    {
        // int → long is a real numeric conversion, not identity.
        Assert
            .Contains(
                "(long)x",
                Rewrite(
                    "class C { long M(int x) { return (long)x; } }"));
    }

    [Fact]
    public void Removes_A_Value_Type_Identity_Cast_Even_When_References_Are_Approximate()
    {
        // The host-fallback floor is scoped to REFERENCE-type casts: a value-type
        // identity cast (int→int) carries no reference nullability, so the approximate-references
        // floor must NOT suppress it. Both TFM models agree it is identity; the cast is dropped even
        // with the floor engaged — only the reference-type path is gated.
        var output
            = RewriteMultiTfm(
                boundSource: "class C { int M() { return (int)Target.Get(); } }",
                newestTfmTargetSource: "class Target { public static int Get() => 0; }",
                olderTfmTargetSource: "class Target { public static int Get() => 0; }",
                referencesAreApproximate: true);

        Assert
            .Contains(
                "return Target.Get();",
                output);

        Assert
            .DoesNotContain(
                "(int)Target.Get()",
                output);
    }

    [Fact]
    public void Removes_An_Identity_Cast()
    {
        // (int)x where x is already int performs no conversion → drop it.
        var output
            = Rewrite(
                "class C { int M(int x) { return (int)x; } }");

        Assert
            .Contains(
                "return x;",
                output);

        Assert
            .DoesNotContain(
                "(int)x",
                output);
    }

    // NOTE: the nullable-suppression case — (string)s where s is string?, which the
    // rewriter KEEPS via SymbolEqualityComparer.IncludeNullability — is not unit-tested
    // here. SemanticModelProvider.ForSingleTree binds against a nullable-DISABLED
    // compilation, so string? and string compare equal and the cast would (correctly,
    // for a nullable-disabled context) be removed. The IncludeNullability guard is
    // effective in real nullable-enabled projects and is covered by the corpus build
    // gate before this rule is wired into the pipeline.
    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new RedundantCastRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Removes_An_Identity_Cast_When_All_Tfms_Agree_It_Is_Identity()
    {
        // The no-over-conservatism counterpart: the SAME shape, but BOTH TFMs reference `int Get()`,
        // so `(int)Target.Get()` is identity under every TFM. The multi-model fold must still STRIP
        // it — a cast identity under ALL TFMs is removed exactly as before, so the multi-TFM safety
        // does not regress genuinely-redundant casts. (Accurate references → no floor.)
        var output
            = RewriteMultiTfm(
                boundSource: "class C { int M() { return (int)Target.Get(); } }",
                newestTfmTargetSource: "class Target { public static int Get() => 0; }",
                olderTfmTargetSource: "class Target { public static int Get() => 0; }");

        Assert
            .Contains(
                "return Target.Get();",
                output);

        Assert
            .DoesNotContain(
                "(int)Target.Get()",
                output);
    }

    // Builds two compilations that SHARE the bound tree (the file under format) but reference
    // DIFFERENT `Target` definitions — the only cross-TFM divergence — then runs the multi-model
    // rewriter with the newest-TFM model as element 0 and the older-TFM model as the extra. Mirrors
    // a multi-TFM project where a referenced member's type differs per TFM.
    // referencesAreApproximate engages the conservative host-fallback floor.
    private static string RewriteMultiTfm(
        string boundSource,
        string newestTfmTargetSource,
        string olderTfmTargetSource,
        bool referencesAreApproximate = false)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    boundSource,
                    path: "C.cs");

        var newestModel
            = ModelForBoundTree(
                syntaxTree,
                newestTfmTargetSource);

        var olderModel
            = ModelForBoundTree(
                syntaxTree,
                olderTfmTargetSource);

        return new RedundantCastRewriter(
            new List<SemanticModel>
            {
                newestModel,
                olderModel,
            },
            referencesAreApproximate)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    // A semantic model for boundTree inside a compilation that also holds the given `Target`
    // definition — so boundTree's `Target.Get()` call binds to THIS TFM's signature.
    private static SemanticModel ModelForBoundTree(
        SyntaxTree boundTree,
        string targetSource)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    targetSource,
                    path: "Target.cs");

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        boundTree,
                        syntaxTree
                    ]);

        return cSharpCompilation
            .GetSemanticModel(
                boundTree);
    }

    [Fact]
    public void Single_Tfm_List_Strips_A_Genuinely_Identity_Cast()
    {
        // A 1-element model list (single-TFM project / single-file mode) must be byte-identical to
        // the single-model path: a genuinely-identity cast is still stripped. Built through the
        // explicit IReadOnlyList<SemanticModel> ctor with one element to exercise the list overload.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class C { int M(int x) { return (int)x; } }");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var output
            = new RedundantCastRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                })
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        Assert
            .Contains(
                "return x;",
                output);

        Assert
            .DoesNotContain(
                "(int)x",
                output);
    }
}
