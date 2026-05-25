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

        Assert.Contains(
            "return s.Length;",
            output);

        Assert.DoesNotContain(
            "s!",
            output);
    }

    // Binds against a NULLABLE-ENABLED compilation (the production BCL-only fallback is
    // nullable-disabled), so the reference-type strip-diff branch is exercised — mirroring the
    // real per-project nullable-aware model the rule runs under in workspace mode.
    private static string Rewrite(
        string source)
        => Rewrite(NullableContextOptions.Enable, source);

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
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Folds_A_Non_Nullable_Value_Type()
    {
        // int count = 0 — a non-nullable value type can never be null, so the `!` is
        // meaningless regardless of nullable context. Drop it.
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
    public void Folds_A_Value_Type_That_Converts_To_A_Value_Type_Even_When_Oblivious()
    {
        // A pure value→value `!` carries no reference nullability, so the narrowed fast path
        // folds it regardless of the nullable context — including a nullable-DISABLED
        // compilation where reference types are oblivious and the strip-diff is blind. This is
        // what separates the always-safe value case from the reference-type self-gate.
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

    private static string RewriteNullableDisabled(
        string source)
        => Rewrite(NullableContextOptions.Disable, source);

    [Fact]
    public void Keeps_A_Maybe_Null_Local_Dereferenced_Non_Null()
    {
        // string? s = p — the model reports s as maybe-null where it is dereferenced, so
        // removing the `!` re-introduces a real CS8602. Keep it.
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
        // A genuinely-nullable-suppressed case: the `!` on a `string?` parameter flows into a
        // non-null return type; removing it re-introduces CS8603. The `!` is load-bearing.
        var output
            = Rewrite(
                "class C { string N(string? s) => s!; }");

        Assert.Contains(
            "s!",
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

        Assert.Contains(
            "s!",
            output);
    }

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
}
