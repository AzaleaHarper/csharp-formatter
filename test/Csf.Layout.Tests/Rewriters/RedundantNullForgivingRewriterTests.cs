using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RedundantNullForgivingRewriterTests
{
    [Fact]
    public void Folds_A_Flow_Proven_Non_Null_Reference()
    {
        // The nullable-aware model proves s non-null where it is dereferenced, so removing the `!`
        // introduces no warning.
        var output
            = Rewrite(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        Assert.Contains(
            "return s.Length;",
            output);

        Assert.DoesNotContain(
            "s!",
            output);
    }

    [Fact]
    public void Folds_A_Non_Nullable_Value_Type()
    {
        // A non-nullable value type can never be null, so the `!` is meaningless in any nullable
        // context.
        var output
            = Rewrite(
                "class C { void M() { int count = 0; int y = count!; } }");

        Assert.Contains(
            "int y = count;",
            output);

        Assert.DoesNotContain(
            "count!",
            output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Constructor_Initializer_Of_A_Nullable_Clean_File()
    {
        // Fast-path shape (clean baseline, member-isolated candidate): a `: base(...)` argument is
        // analyzed in the same flow pass as the ctor body, so it qualifies for the span-limited
        // bind, which must reach the whole-tree verdict.
        var output
            = Rewrite(
                """class B { protected B(string value) { } } class C : B { public C() : base("x"!) { } }""");

        Assert.Contains(
            """base("x")""",
            output);

        Assert.DoesNotContain(
            "\"x\"!",
            output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Field_Initializer()
    {
        // A field initializer is analyzed WITH the constructors, not member-isolated, so the
        // candidate takes the exact whole-tree strip-diff instead of the fast path.
        var output
            = Rewrite(
                """class C { string s = "x"!; }""");

        Assert.Contains(
            """string s = "x";""",
            output);

        Assert.DoesNotContain(
            "\"x\"!",
            output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Method_Body_Of_A_Nullable_Clean_File()
    {
        // Fast-path shape: the span-limited bind must reach the whole-tree verdict. The sibling
        // member makes the member isolation observable.
        var output
            = Rewrite(
                """class C { int M() { string s = "x"; return s!.Length; } int N(string t) => t.Length; }""");

        Assert.Contains(
            "return s.Length;",
            output);

        Assert.DoesNotContain(
            "s!",
            output);
    }

    [Fact]
    public void Folds_A_Value_Type_That_Converts_To_A_Value_Type_Even_When_Oblivious()
    {
        // A pure value-to-value `!` carries no reference nullability, so it folds in any nullable
        // context, including a nullable-DISABLED compilation where the strip-diff is blind.
        var output
            = RewriteNullableDisabled(
                "class C { void M() { int count = 0; int y = count!; } }");

        Assert.Contains(
            "int y = count;",
            output);

        Assert.DoesNotContain(
            "count!",
            output);
    }

    [Fact]
    public void Keeps_A_Forgiving_Load_Bearing_Under_An_Older_Tfm_But_Redundant_Under_The_Newest()
    {
        // The bound file is compiled under two TFMs whose ONLY difference is the referenced
        // `Target.Accept` annotation:
        //   newest TFM: Accept(string?) — `key!` redundant (stripping adds no CS8604);
        //   older  TFM: Accept(string)  — `key!` load-bearing (stripping adds CS8604).
        // Element 0 is the newest-TFM model, so a single-model check would STRIP the `!`; the fold
        // over BOTH models must KEEP it. A real library annotation diverges like this between
        // net9.0 and netstandard2.0.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string value) { } }");

        Assert.Contains(
            "key!",
            output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_In_A_Constructor_Initializer()
    {
        // The riskiest fast-path admission (`: base(...)` arguments) must still veto: the
        // span-limited bind must see the CS8604 the strip re-introduces inside the ctor initializer.
        var output
            = Rewrite(
                """class B { protected B(string value) { } } class C : B { public C(string? p) : base(p!) { } }""");

        Assert.Contains(
            "p!",
            output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_In_A_Field_Initializer()
    {
        // Stripping this `!` re-introduces a CS86xx (possible null assignment), and the whole-tree
        // strip-diff a field-initializer candidate takes sees it.
        var output
            = Rewrite(
                "class C { string s = N()!; static string? N() => null; }");

        Assert.Contains(
            "N()!",
            output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_When_The_File_Has_A_Bind_Error()
    {
        // The parameter reorder rewrote this CALL SITE to the callee's new order
        // `(string value, int n)`, but the compilation the strip-diff binds against still holds the
        // old declaration `(int n, string value)`. The call fails to bind (CS1503), nullable
        // analysis never maps `key` to a parameter, and the CS8604 the `!` guards appears in
        // neither baseline nor candidate. Absence of a warning proves nothing when the file does
        // not bind cleanly: any error-severity diagnostic in the baseline must veto the strip.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!, 1); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(int n, string value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(int n, string value) { } }");

        Assert.Contains(
            "key!",
            output);
    }

    [Fact]
    public void Keeps_A_Maybe_Null_Local_Dereferenced_Non_Null()
    {
        // The model reports s maybe-null where it is dereferenced, so removing the `!`
        // re-introduces a real CS8602.
        var output
            = Rewrite(
                "class C { int M(string? p) { string? s = p; return s!.Length; } }");

        Assert.Contains(
            "s!",
            output);
    }

    [Fact]
    public void Keeps_A_Nullable_Annotated_Parameter_Flowed_Into_A_Non_Null_Context()
    {
        // The `!` on a `string?` parameter flows into a non-null return type; removing it
        // re-introduces CS8603.
        var output
            = Rewrite(
                "class C { string N(string? s) => s!; }");

        Assert.Contains(
            "s!",
            output);
    }

    [Fact]
    public void Keeps_A_Redundant_Forgiving_When_The_Project_Has_An_Approximate_Host_Fallback_Tfm()
    {
        // The host-fallback floor. Both TFM models agree the `!` is redundant (both reference the
        // nullable Accept(string?)), so the fold alone would strip it. But a host-fallback TFM (a
        // netstandard2.0 modelled against net11's annotated references, not its true unannotated
        // facade) makes that agreement unprovable, so the rewriter strips nothing: a kept redundant
        // `!` is a safe false negative, a stripped load-bearing one a new CS8604 in the real build.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                referencesAreApproximate: true);

        Assert.Contains(
            "key!",
            output);
    }

    [Fact]
    public void Keeps_A_Reference_Type_Under_An_Oblivious_Nullable_Context()
    {
        // Under a nullable-DISABLED compilation reference types are oblivious and no nullable
        // warnings exist, so the reference-type branch must not fire. Only the value-type case folds.
        var output
            = RewriteNullableDisabled(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        Assert.Contains(
            "s!",
            output);
    }

    private static string RewriteNullableDisabled(
        string source)
        => Rewrite(
            NullableContextOptions.Disable,
            source);

    [Fact]
    public void Keeps_A_Value_Type_Whose_Conversion_To_A_Reference_Is_Load_Bearing()
    {
        // A value type with an implicit conversion to a nullable reference (like
        // StringValues -> string?): the `!` suppresses the maybe-null the conversion feeds to a
        // non-null parameter, so removing it re-introduces CS8604. Only a value-to-VALUE conversion
        // folds without analysis; this one goes to the strip-diff, which keeps it.
        var output
            = Rewrite(
                """struct S { public static implicit operator string?(S s) => null; } class C { void M(S s) { N(s!); } void N(string x) { } }""");

        Assert.Contains(
            "s!",
            output);
    }

    [Fact]
    public void Keeps_An_Error_Typed_Operand()
    {
        // `undefined` is unresolved (error type) — positive proof of non-nullness is
        // impossible, so the `!` is kept rather than guessed at.
        var output
            = Rewrite(
                "class C { void M() { var y = undefined!; } }");

        Assert.Contains(
            "undefined!",
            output);
    }

    [Fact]
    public void Single_Tfm_List_Strips_A_Genuinely_Redundant_Forgiving()
    {
        // A one-element model list (single-TFM project, single-file mode) behaves as the
        // single-model path: a redundant `!` is still stripped. Built through the
        // IReadOnlyList<SemanticModel> ctor to exercise the list overload.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                NullableContextOptions.Enable,
                syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel,
                })
                .Visit(
                    syntaxTree.GetRoot())
                .ToFullString();

        Assert.Contains(
            "return s.Length;",
            output);

        Assert.DoesNotContain(
            "s!",
            output);
    }

    [Fact]
    public void Single_Tfm_List_With_Approximate_References_Keeps_The_Forgiving()
    {
        // The host-fallback floor also covers the single-TFM netstandard/net4x case (a one-element
        // list whose sole TFM is the approximate one): a redundant `!` is KEPT because csf cannot
        // prove redundancy under references it cannot model.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                NullableContextOptions.Enable,
                syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel,
                },
                referencesAreApproximate: true)
                .Visit(
                    syntaxTree.GetRoot())
                .ToFullString();

        Assert.Contains(
            "s!",
            output);
    }

    [Fact]
    public void Strips_A_Redundant_And_Keeps_A_Load_Bearing_Forgiving_In_Top_Level_Statements()
    {
        // Top-level statements form ONE synthesized Main, so nullable analysis is not
        // member-isolated there: the candidates take the whole-tree strip-diff, which strips the
        // redundant `s!` and keeps the load-bearing `p!` (ReadLine() is maybe-null).
        var output
            = RewriteTopLevel(
                """
                string? p = System.Console.ReadLine();
                string q = p!;
                string s = "x";
                System.Console.WriteLine(q + s!.Length);
                """);

        Assert.Contains(
            "p!",
            output);

        Assert.Contains(
            "s.Length",
            output);

        Assert.DoesNotContain(
            "s!",
            output);
    }

    // Binds the source as TOP-LEVEL STATEMENTS: a ConsoleApplication compilation is required —
    // under the DLL-kind FileSetCompilation a top-level file reports CS8805, and the rewriter's
    // baseline error veto would keep every `!` vacuously instead of exercising the strip-diff.
    private static string RewriteTopLevel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var cSharpCompilation
            = FileSetCompilation.Create(
                NullableContextOptions.Enable,
                [
                    syntaxTree,
                ])
                .WithOptions(
                    new CSharpCompilationOptions(
                        OutputKind.ConsoleApplication,
                        nullableContextOptions: NullableContextOptions.Enable));

        return new RedundantNullForgivingRewriter(
            cSharpCompilation
                .GetSemanticModel(
                    syntaxTree))
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Strips_A_Redundant_And_Keeps_A_Load_Bearing_Forgiving_When_The_File_Has_A_Preexisting_Nullable_Warning()
    {
        // K's CS8602 pre-exists, so the fast path must not fire and the whole-tree diff decides:
        // the redundant `s!` still strips (K's warning precedes the strip point, so its fingerprint
        // span is unshifted and matches the baseline) and the load-bearing `r!` is kept.
        var output
            = Rewrite(
                """
                class C
                {
                    int K(string? q) { return q.Length; }
                    int M() { string s = "x"; return s!.Length; }
                    string L(string? r) => r!;
                }
                """);

        Assert.Contains(
            "return s.Length;",
            output);

        Assert.DoesNotContain(
            "s!",
            output);

        Assert.Contains(
            "r!",
            output);
    }

    // Binds against a NULLABLE-ENABLED compilation (the production BCL-only fallback is
    // nullable-disabled), so the reference-type strip-diff branch is exercised — mirroring the
    // real per-project nullable-aware model the rule runs under in workspace mode.
    private static string Rewrite(
        string source)
        => Rewrite(
            NullableContextOptions.Enable,
            source);

    private static string Rewrite(
        NullableContextOptions nullableContextOptions,
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                nullableContextOptions,
                syntaxTree);

        return new RedundantNullForgivingRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Strips_A_Redundant_Forgiving_When_All_Tfms_Agree_It_Is_Redundant()
    {
        // Both TFMs reference the nullable Accept(string?), so `key!` is redundant under every TFM
        // and the multi-model fold must still strip it: the multi-TFM safety must not keep
        // genuinely redundant `!`s.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }");

        Assert.Contains(
            "Target.Accept(key);",
            output);

        Assert.DoesNotContain(
            "key!",
            output);
    }

    // Builds two nullable-aware compilations that SHARE the bound tree (the file under format)
    // but reference DIFFERENT `Target` definitions — the only cross-TFM divergence — then runs the
    // multi-model rewriter with the newest-TFM model as element 0 and the older-TFM model as the
    // extra. Mirrors a multi-TFM project where a referenced BCL annotation differs per TFM.
    // referencesAreApproximate engages the conservative host-fallback floor.
    private static string RewriteMultiTfm(
        string boundSource,
        string newestTfmTargetSource,
        string olderTfmTargetSource,
        bool referencesAreApproximate = false)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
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

        return new RedundantNullForgivingRewriter(
            new List<SemanticModel>
            {
                newestModel,
                olderModel,
            },
            referencesAreApproximate)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    // A nullable-aware semantic model for boundTree inside a compilation that also holds the given
    // `Target` definition — so boundTree's `Target.Accept(...)` call binds to THIS TFM's signature.
    private static SemanticModel ModelForBoundTree(
        SyntaxTree boundTree,
        string targetSource)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                targetSource,
                path: "Target.cs");

        var cSharpCompilation
            = FileSetCompilation.Create(
                NullableContextOptions.Enable,
                [
                    boundTree,
                    syntaxTree,
                ]);

        return cSharpCompilation
            .GetSemanticModel(
                boundTree);
    }

    [Fact]
    public void Strips_A_Redundant_Forgiving_When_All_Tfms_Are_Accurate_Even_For_A_Value_Type()
    {
        // With accurate references (an all-net{N} multitarget) a `!` redundant under every TFM is
        // still stripped: the floor fires only on a host-fallback TFM. A non-nullable value type is
        // the strongest such case.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { void M() { int count = 0; int y = count!; } }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                NullableContextOptions.Enable,
                syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel,
                },
                referencesAreApproximate: false)
                .Visit(
                    syntaxTree.GetRoot())
                .ToFullString();

        Assert.Contains(
            "int y = count;",
            output);

        Assert.DoesNotContain(
            "count!",
            output);
    }

    [Fact]
    public void Strips_A_Value_Type_Even_When_References_Are_Approximate()
    {
        // The floor covers nullable-sensitive removal only: CS86xx tracks REFERENCE nullability, so
        // a value-to-value `!` is redundant whatever references back the TFM and folds even with
        // the floor engaged.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { void M() { int count = 0; int y = count!; } }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                NullableContextOptions.Enable,
                syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel,
                },
                referencesAreApproximate: true)
                .Visit(
                    syntaxTree.GetRoot())
                .ToFullString();

        Assert.Contains(
            "int y = count;",
            output);

        Assert.DoesNotContain(
            "count!",
            output);
    }
}
