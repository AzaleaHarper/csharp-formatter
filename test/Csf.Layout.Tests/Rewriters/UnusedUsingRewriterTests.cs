using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class UnusedUsingRewriterTests
{
    [Fact]
    public void Keeps_A_Global_Using()
    {
        // A `global using` serves the whole compilation, not this one file — CS8019 here
        // only reflects this file's needs, so v1 KEEPS it.
        var output
            = Rewrite(
                "global using System.Text; class C { void M() { } }");

        Assert
            .Contains(
                "global using System.Text;",
                output);
    }

    [Fact]
    public void Keeps_A_Used_Using()
    {
        // System.Text IS used (StringBuilder) → CS8019 does not fire → KEEP.
        var output
            = Rewrite(
                "using System.Text; class C { StringBuilder M() => new StringBuilder(); }");

        Assert
            .Contains(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Keeps_A_Using_Alias()
    {
        // `using Sb = System.Text.StringBuilder;` — an alias needs its own removal proof;
        // v1 KEEPS it whether or not CS8019 fires.
        var output
            = Rewrite(
                "using Sb = System.Text.StringBuilder; class C { void M() { } }");

        Assert
            .Contains(
                "using Sb = System.Text.StringBuilder;",
                output);
    }

    [Fact]
    public void Keeps_A_Using_Needed_Only_By_A_Nullable_Annotated_Type_Reference()
    {
        // The diagnostics bind runs under a NULLABLE-DISABLED derivative of the model's
        // compilation (perf: skip nullable flow analysis). A using needed ONLY by a
        // nullable-ANNOTATED type reference must still count as used there: `List<string?>?`
        // binds `List<>` from System.Collections.Generic identically under disable (the
        // annotations merely raise CS8632 warnings), so CS8019 does not fire and the using
        // is KEPT — the using-usage set is nullable-independent from the annotation side.
        var output
            = RewriteNullableEnabled(
                "using System.Collections.Generic; class C { List<string?>? M() => null; }");

        Assert
            .Contains(
                "using System.Collections.Generic;",
                output);
    }

    [Fact]
    public void Keeps_A_Using_Needed_Only_Under_One_Tfm()
    {
        // Multi-TFM safety, FOLD. The bound file's `t.Do()` resolves differently per TFM:
        //   newest TFM: `Target` has an INSTANCE `Do()` that shadows the `using N` extension — so
        //               the using contributes nothing and the compiler flags it CS8019 (unnecessary);
        //   older  TFM: `Target` has NO instance `Do()`, so the call resolves ONLY via the `using N`
        //               extension — the using is NEEDED and CS8019 does NOT fire.
        // Element 0 is the newest-TFM model, so the single-model behaviour would REMOVE `using N;`.
        // The fold INTERSECTS the per-TFM unnecessary sets: the older model omits it, so it drops out
        // of the intersection and the using is KEPT — removing it would break the older TFM's build.
        var output
            = RewriteMultiTfm(
                boundSource: "using N; class C { void M(Target t) { t.Do(); } }",
                newestTfmTargetSource: """public class Target { public void Do() { } } namespace N { public static class Ext { public static void Do(this Target t) { } } }""",
                olderTfmTargetSource: """public class Target { } namespace N { public static class Ext { public static void Do(this Target t) { } } }""");

        Assert
            .Contains(
                "using N;",
                output);
    }

    [Fact]
    public void Keeps_A_Using_Static()
    {
        // `using static System.Math;` — v1 KEEPS a using-static regardless of CS8019.
        var output
            = Rewrite(
                "using static System.Math; class C { void M() { } }");

        Assert
            .Contains(
                "using static System.Math;",
                output);
    }

    [Fact]
    public void Keeps_All_Usings_When_A_Nullable_Annotated_File_Has_An_Error()
    {
        // GUARD 1 must survive the nullable-disabled diagnostics derivation: nullable context
        // moves only WARNINGS (CS8632 fires for `string?` under the derived disable), never
        // error-severity diagnostics, so the genuine CS0246 on `Undefined` is still seen and
        // every using is KEPT — a warning must never mask, and never masquerade as, the error
        // veto.
        var output
            = RewriteNullableEnabled(
                "using System.Text; class C { string? _s; Undefined _f; }");

        Assert
            .Contains(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Keeps_All_Usings_When_The_File_Has_An_Unresolved_Symbol()
    {
        // GUARD 1: `Undefined` is unresolved (CS0246), so the per-file compilation is
        // incomplete and System.Text might look unused only because something failed to
        // bind. Every using is KEPT.
        var output
            = Rewrite(
                "using System.Text; class C { Undefined _f; }");

        Assert
            .Contains(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Keeps_An_Extension_Method_Using()
    {
        // `xs.Where(..).Count()` binds `Where`/`Count` from System.Linq even though the
        // namespace never appears as a qualified name. A naive map would wrongly drop
        // System.Linq; the compiler does NOT flag it CS8019, so we KEEP it. This is the
        // case that proves the rule trusts the compiler, not a hand-rolled map.
        var output
            = Rewrite(
                """using System.Collections.Generic; using System.Linq; class C { int M(List<int> xs) => xs.Where(x => x > 0).Count(); }""");

        Assert
            .Contains(
                "using System.Linq;",
                output);

        Assert
            .Contains(
                "using System.Collections.Generic;",
                output);
    }

    [Fact]
    public void Keeps_An_Unused_Using_That_Carries_A_Comment()
    {
        // The file-header comment is parsed as the first using's leading trivia; removing
        // the (unused) using would silently drop the comment. KEEP it (v1 no-comment-loss).
        var output
            = Rewrite(
                "// Copyright 2026 Example.\nusing System.Text;\nclass C { int M() => 0; }");

        Assert
            .Contains(
                "// Copyright 2026 Example.",
                output);

        Assert
            .Contains(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Keeps_Usings_Needed_Only_By_An_Inactive_If_Branch()
    {
        // THE BUG. `System.Runtime.Serialization` is needed only inside a disabled
        // `#if LEGACY` branch (LEGACY undefined here) by the TYPE `SerializationInfo` — whose
        // name does NOT match the namespace leaf (`Serialization`). The old namespace-leaf
        // guard missed it and removed the using, breaking the build when LEGACY is defined.
        // Likewise `System` is needed there by `Console`. With identifier-bearing disabled
        // text in the file, BOTH usings are conservatively KEPT.
        var output
            = Rewrite(
                """
                using System;
                using System.Runtime.Serialization;
                class C
                {
                #if LEGACY
                    void M(SerializationInfo info)
                    {
                        Console.WriteLine(info);
                    }
                #endif
                    int N() => 0;
                }
                """);

        Assert
            .Contains(
                "using System;",
                output);

        Assert
            .Contains(
                "using System.Runtime.Serialization;",
                output);
    }

    [Fact]
    public void Removes_A_Plainly_Unused_Using()
    {
        // The file names nothing from System.Text → the compiler flags it CS8019 → remove.
        // No disabled text at all → the common case, full cleanup preserved.
        var output
            = Rewrite(
                "using System.Text; class C { int M() => 0; }");

        Assert
            .DoesNotContain(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Removes_A_Using_Unnecessary_Under_Every_Tfm()
    {
        // No-over-conservatism counterpart: the SAME multi-TFM shape, but `Target` has the instance
        // `Do()` under BOTH TFMs, so `using N;` is unnecessary (CS8019) under every TFM. The fold's
        // intersection keeps the span, so the using is still REMOVED — a using unused under ALL TFMs
        // is dropped exactly as before, so the multi-TFM safety does not regress genuine removals.
        var output
            = RewriteMultiTfm(
                boundSource: "using N; class C { void M(Target t) { t.Do(); } }",
                newestTfmTargetSource: """public class Target { public void Do() { } } namespace N { public static class Ext { public static void Do(this Target t) { } } }""",
                olderTfmTargetSource: """public class Target { public void Do() { } } namespace N { public static class Ext { public static void Do(this Target t) { } } }""");

        Assert
            .DoesNotContain(
                "using N;",
                output);
    }

    // Builds two compilations that SHARE the bound tree (the file under format) but reference
    // DIFFERENT `Target` / namespace `N` definitions — so the bound file's `using N;` is necessary
    // under one TFM and unnecessary (CS8019) under the other — then runs the multi-model rewriter
    // with the newest-TFM model as element 0 and the older-TFM model as the extra. Mirrors a
    // multi-TFM project where a referenced API shape differs per TFM (the fold the rule applies in
    // workspace mode, where SemanticModelProvider.AllModelsForTree binds the same bound tree in each
    // per-TFM compilation).
    private static string RewriteMultiTfm(
        string boundSource,
        string newestTfmTargetSource,
        string olderTfmTargetSource)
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

        return new UnusedUsingRewriter(
            new List<SemanticModel>
            {
                newestModel,
                olderModel,
            })
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    // A semantic model for boundTree inside a compilation that also holds the given support source
    // (the `Target` type and namespace `N`) — so boundTree's `using N;` / `t.Do()` bind to THIS
    // TFM's API shape.
    private static SemanticModel ModelForBoundTree(
        SyntaxTree boundTree,
        string supportSource)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    supportSource,
                    path: "Support.cs");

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
    public void Removes_An_Unused_Using_In_A_File_With_A_Nullable_Enable_Directive()
    {
        // An in-source `#nullable enable` directive re-enables annotations + warnings for its
        // span even under the derived DISABLE option — so `string?` after it raises no CS8632
        // and, more importantly, CS8019 on the unused System.Text is unchanged: the directive
        // only shrinks the perf win, never the verdict. (The directive sits AFTER the usings,
        // so it does not trip the per-using ContainsDirectives keep.)
        var output
            = RewriteNullableEnabled(
                """
                using System.Text;
                #nullable enable
                class C { string? M(string? s) => s; }
                """);

        Assert
            .DoesNotContain(
                "using System.Text;",
                output);
    }

    [Fact]
    public void Removes_An_Unused_Using_In_A_Nullable_Enabled_File_With_Annotations()
    {
        // THE CS8632-UNDER-DISABLE CASE. The compilation is nullable-ENABLED; the diagnostics
        // bind derives a nullable-DISABLED compilation for speed, under which every `string?`
        // annotation raises CS8632 ("annotation in a '#nullable' context that is disabled").
        // CS8632 is a WARNING, so it must neither trip the error veto nor perturb CS8019 —
        // the genuinely-unused System.Text is still removed.
        var output
            = RewriteNullableEnabled(
                "using System.Text; class C { string? M(string? s) => s; }");

        Assert
            .DoesNotContain(
                "using System.Text;",
                output);
    }

    // Like Rewrite, but the model's compilation is built nullable-ENABLED — the shape a
    // <Nullable>enable</Nullable> project loads with — so the rewriter's nullable-DISABLED
    // diagnostics derivation (SemanticModelRebind.OntoNodeTreeWithNullableDisabled) is a real
    // options change, not the fallback path's no-op.
    private static string RewriteNullableEnabled(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    NullableContextOptions.Enable,
                    syntaxTree);

        return new UnusedUsingRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Removes_An_Unused_Using_When_Disabled_Text_Has_No_Identifiers()
    {
        // NOT over-broad: the file HAS a disabled `#if` branch, but its only disabled text is
        // punctuation / digits — it carries NO identifier that could be a hidden type or
        // namespace reference, so the file-level veto does NOT trip and the genuinely-unused
        // `System.Text` is still REMOVED. This proves the fix keys on identifiers, not merely
        // the presence of any `#if`. (Disabled text is raw, so a real word inside a COMMENT
        // counts as an identifier and would conservatively keep the using — by design.)
        var output
            = Rewrite(
                """
                using System.Text;
                class C
                {
                #if FALSE
                    // 1234 ... !!! ===
                #endif
                    int M() => 0;
                }
                """);

        Assert
            .DoesNotContain(
                "using System.Text;",
                output);
    }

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

        return new UnusedUsingRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Single_Tfm_List_Removes_A_Plainly_Unused_Using()
    {
        // A 1-element model list (single-TFM project / single-file mode) must be byte-identical to
        // the single-model path: a plainly-unused using is still removed. Built through the explicit
        // IReadOnlyList<SemanticModel> ctor with one element to exercise the list overload.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "using System.Text; class C { int M() => 0; }");

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var output
            = new UnusedUsingRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                })
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        Assert
            .DoesNotContain(
                "using System.Text;",
                output);
    }
}
