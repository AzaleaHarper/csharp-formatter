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
        // string s = "x" — the nullable-aware model proves s is non-null where it is
        // dereferenced, so removing the `!` introduces no warning. Drop it.
        var output
            = Rewrite(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        Assert
            .Contains(
                "return s.Length;",
                output);

        Assert
            .DoesNotContain(
                "s!",
                output);
    }

    [Fact]
    public void Folds_A_Non_Nullable_Value_Type()
    {
        // int count = 0 — a non-nullable value type can never be null, so the `!` is
        // meaningless regardless of nullable context. Drop it.
        var output
            = Rewrite(
                "class C { void M() { int count = 0; int y = count!; } }");

        Assert
            .Contains(
                "int y = count;",
                output);

        Assert
            .DoesNotContain(
                "count!",
                output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Constructor_Initializer_Of_A_Nullable_Clean_File()
    {
        // FAST-PATH shape (clean baseline + member-isolated candidate): a `: base(...)`
        // argument is analyzed in the same flow pass as the ctor body, so it qualifies for
        // the span-limited bind — which must reach the whole-tree verdict: `"x"` is
        // non-null, the `!` strips.
        var output
            = Rewrite(
                """class B { protected B(string value) { } } class C : B { public C() : base("x"!) { } }""");

        Assert
            .Contains(
                """base("x")""",
                output);

        Assert
            .DoesNotContain(
                "\"x\"!",
                output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Field_Initializer()
    {
        // A field initializer is analyzed WITH the constructors, not member-isolated — the
        // candidate is disqualified from the fast path, and the exact whole-tree strip-diff
        // must still run and strip the redundant `!` exactly as before.
        var output
            = Rewrite(
                """class C { string s = "x"!; }""");

        Assert
            .Contains(
                """string s = "x";""",
                output);

        Assert
            .DoesNotContain(
                "\"x\"!",
                output);
    }

    [Fact]
    public void Folds_A_Redundant_Forgiving_In_A_Method_Body_Of_A_Nullable_Clean_File()
    {
        // FAST-PATH shape: CS86xx-clean baseline + method-body candidate → the span-limited
        // bind must reach the same verdict as the whole-tree strip-diff and strip the `!`.
        // The sibling member makes the member isolation observable.
        var output
            = Rewrite(
                """class C { int M() { string s = "x"; return s!.Length; } int N(string t) => t.Length; }""");

        Assert
            .Contains(
                "return s.Length;",
                output);

        Assert
            .DoesNotContain(
                "s!",
                output);
    }

    [Fact]
    public void Folds_A_Value_Type_That_Converts_To_A_Value_Type_Even_When_Oblivious()
    {
        // A pure value→value `!` carries no reference nullability, so the narrowed fast path
        // folds it regardless of the nullable context — including a nullable-DISABLED
        // compilation where reference types are oblivious and the strip-diff is blind. This is
        // what separates the always-safe value case from the reference-type self-gate.
        var output
            = RewriteNullableDisabled(
                "class C { void M() { int count = 0; int y = count!; } }");

        Assert
            .Contains(
                "int y = count;",
                output);

        Assert
            .DoesNotContain(
                "count!",
                output);
    }

    [Fact]
    public void Keeps_A_Forgiving_Load_Bearing_Under_An_Older_Tfm_But_Redundant_Under_The_Newest()
    {
        // Multi-TFM safety — the MoreLINQ regression. The bound file (`C`) is compiled
        // under two TFMs whose ONLY difference is the referenced `Target.Accept` annotation:
        //   newest TFM: Accept(string?) — `key!` redundant (stripping adds no CS8604);
        //   older  TFM: Accept(string)  — `key!` load-bearing (stripping adds CS8604).
        // Element 0 is the newest-TFM model (csf binds the newest resolvable TFM per #240), so the
        // single-model behaviour would STRIP the `!`. The fold over BOTH TFM models must KEEP it,
        // because it is load-bearing under the older TFM — mirroring MoreLINQ's IEqualityComparer
        // annotation divergence (redundant under net9.0, needed under netstandard2.0).
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string value) { } }");

        Assert
            .Contains(
                "key!",
                output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_In_A_Constructor_Initializer()
    {
        // The riskiest fast-path admission (`: base(...)` arguments) must still VETO: the
        // baseline is clean and the candidate qualifies, so the span-limited bind runs — and
        // it must see the CS8604 the strip re-introduces inside the ctor initializer, keeping
        // the `!` exactly as the whole-tree diff would.
        var output
            = Rewrite(
                """class B { protected B(string value) { } } class C : B { public C(string? p) : base(p!) { } }""");

        Assert
            .Contains(
                "p!",
                output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_In_A_Field_Initializer()
    {
        // The exact-path counterpart to the strippable field initializer: stripping this `!`
        // re-introduces a CS86xx (possible null assignment), so the whole-tree strip-diff —
        // which a field-initializer candidate must still take — keeps it.
        var output
            = Rewrite(
                "class C { string s = N()!; static string? N() => null; }");

        Assert
            .Contains(
                "N()!",
                output);
    }

    [Fact]
    public void Keeps_A_Load_Bearing_Forgiving_When_The_File_Has_A_Bind_Error()
    {
        // #283 minimal repro. The whole-set parameter reorder rewrote this CALL SITE to the
        // callee's NEW parameter order `(string value, int n)`, but the compilation the
        // strip-diff binds against still carries the STALE declaration `(int n, string value)`
        // (the pre-reorder sibling tree). The call fails to bind (CS1503), nullable analysis
        // never maps `key` to a parameter, and the CS8604 the `!` guards appears in NEITHER
        // the baseline NOR the stripped candidate — so the strip-diff "proves" redundancy
        // against a broken compilation and strips a load-bearing `!` (the corpus `_state.Email!`
        // regression). Absence of a warning proves nothing when the file does not bind
        // cleanly: any error-severity diagnostic in the baseline must VETO the strip.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!, 1); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(int n, string value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(int n, string value) { } }");

        Assert
            .Contains(
                "key!",
                output);
    }

    [Fact]
    public void Keeps_A_Maybe_Null_Local_Dereferenced_Non_Null()
    {
        // string? s = p — the model reports s as maybe-null where it is dereferenced, so
        // removing the `!` re-introduces a real CS8602. Keep it.
        var output
            = Rewrite(
                "class C { int M(string? p) { string? s = p; return s!.Length; } }");

        Assert
            .Contains(
                "s!",
                output);
    }

    [Fact]
    public void Keeps_A_Nullable_Annotated_Parameter_Flowed_Into_A_Non_Null_Context()
    {
        // A genuinely-nullable-suppressed case: the `!` on a `string?` parameter flows into a
        // non-null return type; removing it re-introduces CS8603. The `!` is load-bearing.
        var output
            = Rewrite(
                "class C { string N(string? s) => s!; }");

        Assert
            .Contains(
                "s!",
                output);
    }

    [Fact]
    public void Keeps_A_Redundant_Forgiving_When_The_Project_Has_An_Approximate_Host_Fallback_Tfm()
    {
        // The conservative host-fallback FLOOR — the REAL MoreLINQ fix. Both TFM models
        // AGREE the `!` is redundant (both reference the nullable Accept(string?)), so the slice-3a
        // fold alone would STRIP it. But here the project has a host-fallback TFM (e.g. a
        // netstandard2.0 modelled against net11's annotated TPA, not its true unannotated facade) —
        // so the models' agreement is built on a LIE csf cannot prove. With the floor engaged the
        // rewriter strips NOTHING and the `!` SURVIVES: a kept-but-redundant `!` is a safe
        // false-negative; the stripped-but-load-bearing `!` it prevents is the net-new CS8604 under
        // the real netstandard2.0 build. (RED before the gate: the fold strips because both agree.)
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                referencesAreApproximate: true);

        Assert
            .Contains(
                "key!",
                output);
    }

    [Fact]
    public void Keeps_A_Reference_Type_Under_An_Oblivious_Nullable_Context()
    {
        // SELF-GATING: under a nullable-DISABLED compilation reference types are oblivious
        // (NullableAnnotation.None) and no nullable warnings exist, so the reference-type
        // branch must not fire — the `!` is kept. Only the always-safe value-type case folds.
        var output
            = RewriteNullableDisabled(
                """class C { int M() { string s = "x"; return s!.Length; } }""");

        Assert
            .Contains(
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
        // Gap-2a regression: a value type with an implicit conversion to a nullable reference
        // (mirrors StringValues→string?). The `!` suppresses the maybe-null the conversion
        // yields where it feeds a non-null parameter; removing it re-introduces CS8604, so the
        // `!` is load-bearing. The narrowed value-type fast path must NOT fold it — only a
        // value→VALUE conversion folds without analysis; this value→reference case is decided
        // by the strip-diff, which keeps it.
        var output
            = Rewrite(
                """struct S { public static implicit operator string?(S s) => null; } class C { void M(S s) { N(s!); } void N(string x) { } }""");

        Assert
            .Contains(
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

        Assert
            .Contains(
                "undefined!",
                output);
    }

    [Fact]
    public void Single_Tfm_List_Strips_A_Genuinely_Redundant_Forgiving()
    {
        // A 1-element model list (single-TFM project / single-file mode) must be byte-identical to
        // the single-model path: a genuinely-redundant `!` is still stripped. Built through the
        // explicit IReadOnlyList<SemanticModel> ctor with one element to exercise the list overload.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """class C { int M() { string s = "x"; return s!.Length; } }""");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    NullableContextOptions.Enable,
                    syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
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
                "return s.Length;",
                output);

        Assert
            .DoesNotContain(
                "s!",
                output);
    }

    [Fact]
    public void Single_Tfm_List_With_Approximate_References_Keeps_The_Forgiving()
    {
        // The host-fallback floor also covers the single-TFM netstandard/net4x case (a one-element
        // model list whose sole TFM is the approximate one): a genuinely-redundant `!` is KEPT
        // because csf cannot prove redundancy under the unmodelable references. This is ≈ today's
        // behaviour — shallow-parse saw such a file Nullable=disabled and the rule never fired.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """class C { int M() { string s = "x"; return s!.Length; } }""");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    NullableContextOptions.Enable,
                    syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                },
                referencesAreApproximate: true)
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        Assert
            .Contains(
                "s!",
                output);
    }

    [Fact]
    public void Strips_A_Redundant_And_Keeps_A_Load_Bearing_Forgiving_In_Top_Level_Statements()
    {
        // Top-level statements all form ONE synthesized Main, so nullable analysis is NOT
        // member-isolated there — the candidates are disqualified from the fast path, and the
        // exact whole-tree strip-diff decides them exactly as before: the redundant `s!`
        // strips, the load-bearing `p!` (ReadLine() is maybe-null) is kept.
        var output
            = RewriteTopLevel(
                """
                string? p = System.Console.ReadLine();
                string q = p!;
                string s = "x";
                System.Console.WriteLine(q + s!.Length);
                """);

        Assert
            .Contains(
                "p!",
                output);

        Assert
            .Contains(
                "s.Length",
                output);

        Assert
            .DoesNotContain(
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
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    NullableContextOptions.Enable,
                    [
                        syntaxTree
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
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Strips_A_Redundant_And_Keeps_A_Load_Bearing_Forgiving_When_The_File_Has_A_Preexisting_Nullable_Warning()
    {
        // NON-EMPTY baseline: K's CS8602 pre-exists, so the fast path must not fire and the
        // exact whole-tree diff decides both candidates exactly as before — the redundant `s!`
        // still strips (K's warning PRECEDES the strip point, so its fingerprint span is
        // unshifted and matches the baseline) and the load-bearing `r!` is still kept.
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

        Assert
            .Contains(
                "return s.Length;",
                output);

        Assert
            .DoesNotContain(
                "s!",
                output);

        Assert
            .Contains(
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
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    nullableContextOptions,
                    syntaxTree);

        return new RedundantNullForgivingRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Strips_A_Redundant_Forgiving_When_All_Tfms_Agree_It_Is_Redundant()
    {
        // The no-over-conservatism counterpart: the SAME shape, but BOTH TFMs reference the
        // nullable Accept(string?), so `key!` is redundant under every TFM. The multi-model fold
        // must still STRIP it — a `!` redundant under ALL TFMs is removed exactly as before, so
        // the multi-TFM safety does not regress genuinely-redundant cases.
        var output
            = RewriteMultiTfm(
                boundSource: """
                    #nullable enable
                    class C { void M(string? key) { Target.Accept(key!); } }
                    """,
                newestTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }",
                olderTfmTargetSource: "#nullable enable\nclass Target { public static void Accept(string? value) { } }");

        Assert
            .Contains(
                "Target.Accept(key);",
                output);

        Assert
            .DoesNotContain(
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

        return new RedundantNullForgivingRewriter(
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

    // A nullable-aware semantic model for boundTree inside a compilation that also holds the given
    // `Target` definition — so boundTree's `Target.Accept(...)` call binds to THIS TFM's signature.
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
                    NullableContextOptions.Enable,
                    [
                        boundTree,
                        syntaxTree
                    ]);

        return cSharpCompilation
            .GetSemanticModel(
                boundTree);
    }

    [Fact]
    public void Strips_A_Redundant_Forgiving_When_All_Tfms_Are_Accurate_Even_For_A_Value_Type()
    {
        // No-over-conservatism: with accurate references (the all-net{N} multitarget case, gate
        // false) a `!` redundant under every TFM is still stripped — the floor fires ONLY on a
        // host-fallback TFM, never on accurate ones. A non-nullable value type is the strongest
        // such case (nullable-independent), so it must still fold when references are accurate.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class C { void M() { int count = 0; int y = count!; } }");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    NullableContextOptions.Enable,
                    syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                },
                referencesAreApproximate: false)
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        Assert
            .Contains(
                "int y = count;",
                output);

        Assert
            .DoesNotContain(
                "count!",
                output);
    }

    [Fact]
    public void Strips_A_Value_Type_Even_When_References_Are_Approximate()
    {
        // The host-fallback floor is scoped to NULLABLE-SENSITIVE removal: CS86xx
        // tracks REFERENCE nullability only, so a value→value `!` is redundant regardless of
        // which references back the TFM. The floor must therefore NOT suppress it — only the
        // reference-type strip-diff is gated by the approximate references. A non-nullable value
        // type converted to a value type folds even with the floor engaged.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class C { void M() { int count = 0; int y = count!; } }");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    NullableContextOptions.Enable,
                    syntaxTree);

        var output
            = new RedundantNullForgivingRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                },
                referencesAreApproximate: true)
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        Assert
            .Contains(
                "int y = count;",
                output);

        Assert
            .DoesNotContain(
                "count!",
                output);
    }
}
