using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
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

        Assert.Contains(
            "global using System.Text;",
            output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        return new UnusedUsingRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Keeps_A_Used_Using()
    {
        // System.Text IS used (StringBuilder) → CS8019 does not fire → KEEP.
        var output
            = Rewrite(
                "using System.Text; class C { StringBuilder M() => new StringBuilder(); }");

        Assert.Contains(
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

        Assert.Contains(
            "using Sb = System.Text.StringBuilder;",
            output);
    }

    [Fact]
    public void Keeps_A_Using_Static()
    {
        // `using static System.Math;` — v1 KEEPS a using-static regardless of CS8019.
        var output
            = Rewrite(
                "using static System.Math; class C { void M() { } }");

        Assert.Contains(
            "using static System.Math;",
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

        Assert.Contains(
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

        Assert.Contains(
            "using System.Linq;",
            output);

        Assert.Contains(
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

        Assert.Contains(
            "// Copyright 2026 Example.",
            output);

        Assert.Contains(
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

        Assert.Contains(
            "using System;",
            output);

        Assert.Contains(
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

        Assert.DoesNotContain(
            "using System.Text;",
            output);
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

        Assert.DoesNotContain(
            "using System.Text;",
            output);
    }
}
