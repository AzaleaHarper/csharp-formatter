using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="UnusedPrivateMemberRewriter"/> (Slice 1 — CS0169 fields).
/// Mirrors <see cref="UnusedUsingRewriterTests"/>: a single-tree compilation is built, the
/// COMPILATION is asserted to genuinely emit <c>CS0169</c> in the arrange (so a "removed"
/// assertion is never vacuous), and the rewriter is run with the <c>workspaceIsFullySound</c>
/// flag set.
/// </summary>
/// <remarks>
/// Soundness is injected via the ctor (Csf.Layout does not depend on Csf.Workspace, so the
/// rewriter cannot read <c>SemanticModelProvider</c> — the flag is threaded in, exactly as
/// production does from <c>FormatRunner</c>). No process-global state is touched, so the
/// tests are parallel-safe.
/// </remarks>
public sealed class UnusedPrivateMemberRewriterTests
{
    [Fact]
    public void Drops_A_Region_Pair_Fully_Contained_In_The_Removed_Member()
    {
        // A #region matched by its #endregion INSIDE the removed span cannot
        // orphan anything — dropping the pair avoids leaving an empty husk.
        const string source
            = """
            class C
            {
                private void Dead()
                {
                    #region Inner
                    int x = 1;
                    #endregion
                }
                public void Kept() { }
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);

        Assert
            .DoesNotContain(
                "#region",
                rewritten);
    }

    [Fact]
    public void Keeps_A_Called_Partial_Method_Implementation()
    {
        // A partial-method IMPLEMENTATION (`partial void M(){...}`) that IS called must be kept.
        // The call `M()` binds to the DEFINITION part, whose canonical node is anchored live; the
        // impl part canonicalizes to the SAME node, so it is live too. (Removing a split partial is
        // a cross-file edit csf does not do, so the impl is also excluded from removal outright.)
        const string source
            = """partial class C { partial void M(); public void P(){ M(); } partial void M(){} }""";

        Assert
            .Contains(
                "void M(){",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Called_Private_Method()
    {
        const string source
            = "class C { private void Helper(){} public void Use(){ Helper(); } }";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Braceless_Else_Body()
    {
        // `_x = 5` is the braceless body of an `else` — its ExpressionStatement's parent is an
        // IfStatement, not a BlockSyntax. Dropping it would force IfStatement.Update with a null
        // `else` statement (a crash). Out of the safe subset → the field is KEPT. M is kept LIVE
        // (called by public Use) so the field's KEEP is decided by the CS0414 braceless gate under
        // test — not by EDGE A removing a dead M and then sweeping the now-CS0169 field.
        const string source
            = """class C { private int _x; void M(bool c){ if (c) {} else _x = 5; } public void Use(){ M(true); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Braceless_If_Body()
    {
        // `_x = 5` is the braceless body of an `if` — its ExpressionStatement's parent is an
        // IfStatement, not a BlockSyntax. Removing it would force IfStatement.Update with a null
        // `statement` slot (ArgumentNullException). Out of the safe subset → the field is KEPT. M
        // is kept LIVE (called by public Use) so the field's KEEP is decided by the CS0414
        // braceless gate under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C { private int _x; void M(bool c){ if (c) _x = 5; } public void Use(){ M(true); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Braceless_Using_Body()
    {
        // `_x = 5` is the braceless body of a `using` — its ExpressionStatement's parent is a
        // UsingStatement, not a BlockSyntax. Out of the safe subset → the field is KEPT. M is kept
        // LIVE (called by public Use) so the field's KEEP is decided by the CS0414 braceless gate
        // under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C : System.IDisposable { public void Dispose(){} private int _x; void M(){ using (this) _x = 5; } public void Use(){ M(); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Braceless_While_Body()
    {
        // `_x = 5` is the braceless body of a `while` — its ExpressionStatement's parent is a
        // WhileStatement, not a BlockSyntax. Out of the safe subset → the field is KEPT. M is kept
        // LIVE (called by public Use) so the field's KEEP is decided by the CS0414 braceless gate
        // under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C { private int _x; void M(bool c){ while (c) _x = 5; } public void Use(){ M(false); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_For_Initializer()
    {
        // `_x = 0` is the initializer of a `for` — NOT a standalone ExpressionStatement. Partial
        // surgery on the `for` is out of the safe subset, so the field is KEPT. M is kept LIVE
        // (called by public Use) so the field's KEEP is decided by the CS0414 for-initializer gate
        // under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C { private int _x; void M(){ for (_x = 0; ;) break; } public void Use(){ M(); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Labeled_Statement()
    {
        // `_x = 5` is the statement of a label (`L:`) — its ExpressionStatement's parent is a
        // LabeledStatement, not a BlockSyntax. Dropping it would force LabeledStatement.Update
        // with a null `statement`. Out of the safe subset → the field is KEPT. M is kept LIVE
        // (called by public Use) so the field's KEEP is decided by the CS0414 labeled-statement
        // gate under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C { private int _x; void M(){ goto L; L: _x = 5; } public void Use(){ M(); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Sibling_Partial()
    {
        // `_x` is declared (and CS0414) in the file being rewritten, but its only assignment
        // lives in a hand-written sibling partial — a tree csf cannot edit this pass. The
        // declaration is KEPT (deleting it would orphan the sibling's `_x = 7;`).
        const string declaringSource
            = "partial class C { private int _x = 1; }";

        const string siblingSource
            = "partial class C { void S(){ _x = 7; } }";

        AssertTwoTreeCompilationEmitsCs0414(
            declaringSource,
            siblingSource);

        Assert
            .Contains(
                "_x",
                RewriteDeclaringFileInTwoTreeWorkspace(
                    declaringSource,
                    siblingSource));
    }

    // Pins non-vacuousness for the sibling-partial keep: the WHOLE-compilation CS0414 fires
    // (the field is assigned across both trees yet never read), so "kept" is a real keep
    // decision, not the absence of a diagnostic.
    private static void AssertTwoTreeCompilationEmitsCs0414(
        string declaringSource,
        string siblingSource)
        => Assert
            .Contains(
                TwoTreeCompilation(
                    declaringSource,
                    siblingSource)
                    .Compilation
                    .GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS0414");

    [Fact]
    public void Keeps_A_Cs0414_Field_Assigned_In_A_Switch_Section()
    {
        // `_x = 5` is a statement of a `switch` `case` section — its ExpressionStatement's parent
        // is a SwitchSectionSyntax, not a BlockSyntax. Removing it does NOT crash but SILENTLY
        // drops the write (also wrong). The block-parent gate KEEPS the field instead. M is kept
        // LIVE (called by public Use) so the field's KEEP is decided by the CS0414 switch-section
        // gate under test — not by EDGE A removing a dead M and sweeping the field.
        const string source
            = """class C { private int _x; void M(int n){ switch (n) { case 1: _x = 5; break; } } public void Use(){ M(1); } }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Cs0414_Field_Whose_Assignment_Is_A_Sub_Expression()
    {
        // `_x = 5` is nested inside `_y = (_x = 5)` — not a standalone statement. Removing the
        // declarator would orphan the sub-expression assignment, so the field is KEPT.
        const string source
            = """class C { private int _x; int _y; C(){ _y = (_x = 5); } public int R() => _y; }""";

        AssertEmitsCs0414(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Dead_Field_When_The_Project_Is_Multi_Tfm()
    {
        // Multi-TFM safety, the CONSERVATIVE GATE. `_seed` is genuinely dead (CS0169)
        // under EVERY TFM — the single-model path REMOVES it (see the single-model counterpart
        // below). But folding the whole-compilation removal signals over every per-TFM model is
        // prohibitive at scale, so a MULTI-TFM project (a 2-element model list here) removes NOTHING:
        // `_seed` is KEPT. A safe false-negative ≈ today's behaviour for a multi-TFM file.
        var output
            = RewriteMultiTfm(
                "partial class C { private int _seed; public int Pub() => 0; }");

        Assert
            .Contains(
                "_seed",
                output);
    }

    [Fact]
    public void Keeps_A_Dead_Method_When_The_File_Has_An_Unrelated_Error()
    {
        // CS0246 (Undefined) trips HasErrors -> the whole file's removal is vetoed.
        const string source
            = "class C { private void Helper(){} Undefined _f; }";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Dead_Method_When_The_Project_Is_Multi_Tfm()
    {
        // Multi-TFM safety, the CONSERVATIVE GATE for the METHOD path. `Helper` is
        // private, uncalled anywhere, so reachability reports it dead under every TFM — the
        // single-model path REMOVES it (see the single-model counterpart below). But a MULTI-TFM
        // project (a 2-element model list) removes NOTHING — folding the whole-compilation
        // reachability over every per-TFM model is prohibitive at scale — so `Helper` is KEPT.
        var output
            = RewriteMultiTfm(
                "partial class C { private void Helper(){} public int Pub() => 0; }");

        Assert
            .Contains(
                "Helper",
                output);
    }

    // Runs the rewriter on boundSource as a MULTI-TFM file: a 2-element model list (element 0 a
    // primary model, plus one extra TFM model, both binding the SAME bound tree inside their own
    // compilations — mirroring AllModelsForTree's per-TFM compilations). The conservative gate
    // keys on the list having more than one element, so the multi-TFM no-op is exercised
    // regardless of the siblings' content. The workspace is sound so the ONLY thing vetoing removal
    // is the multi-TFM gate under test.
    private static string RewriteMultiTfm(
        string boundSource)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    boundSource,
                    path: "/proj/C.cs");

        return new UnusedPrivateMemberRewriter(
            new List<SemanticModel>
            {
                ModelForBoundTree(
                    syntaxTree,
                    "partial class C { public int OtherA() => 0; }"),
                ModelForBoundTree(
                    syntaxTree,
                    "partial class C { public int OtherB() => 0; }"),
            },
            workspaceFullySound: true)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    // A semantic model for boundTree inside a compilation that also holds the given sibling partial
    // (a second tree at a distinct path). Two such models — built around the SAME bound tree —
    // make the rewriter's model list multi-element, the signal the conservative multi-TFM gate keys
    // on.
    private static SemanticModel ModelForBoundTree(
        SyntaxTree boundTree,
        string siblingSource)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    siblingSource,
                    path: "/proj/C.Other.cs");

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
    public void Keeps_A_Dead_Method_When_The_Workspace_Is_Not_Sound()
    {
        const string source
            = "class C { private void Helper(){} }";

        Assert
            .Contains(
                "Helper",
                RewriteInUnsoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Dead_Method_Whose_Trivia_Carries_Conditional_Directives()
    {
        // Non-region directives (#if/#endif machinery) change compilation
        // activity; relocating them is not provably meaning-preserving, so a
        // dead member carrying any is kept instead (safe false-negative —
        // strictly better than the old behaviour of orphaning the #endif).
        const string source
            = """
            class C
            {
            #if !SOME_UNDEFINED_SYMBOL
                private void Dead() { }
            #endif
                public void Kept() { }
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "Dead",
                rewritten);

        Assert
            .Contains(
                "#if !SOME_UNDEFINED_SYMBOL",
                rewritten);
    }

    [Fact]
    public void Keeps_A_Field_Assigned_A_Method_Call_Result()
    {
        // A side-effecting RHS (`_x = F()`) never even raises CS0414 — the compiler counts the
        // field as used. The rule therefore keeps it (no diagnostic to act on), which is the
        // correct outcome the safe subset demands.
        const string source
            = "class C { private int _x; int F() => 1; C(){ _x = F(); } }";

        Assert
            .DoesNotContain(
                ModelFor(
                    source)
                    .Compilation
                    .GetDiagnostics(),
                diagnostic => diagnostic
                    .Id is "CS0414"
                        or "CS0169");

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Field_Assigned_A_Property_Value()
    {
        // A property RHS (`_x = P`) also suppresses CS0414 (the getter is a use). Kept.
        const string source
            = "class C { private int _x; int P => 1; C(){ _x = P; } }";

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Field_Named_In_The_Disabled_If_Text_Of_Another_File_Of_Its_Type()
    {
        Assert
            .Contains(
                "int _count",
                RewriteDeclaringFileInTwoTreeWorkspace(
                    "partial class C { private int _count; }",
                    "partial class C { public void Run() {\n#if NEVER\n _count++;\n#endif\n } }"));
    }

    [Fact]
    public void Keeps_A_Field_Only_Compound_Assigned()
    {
        // `_x += 1` READS `_x` (read-modify-write), so the field is neither never-used (CS0169)
        // nor assigned-but-unread (CS0414) — no diagnostic fires and the field is kept. M is kept
        // LIVE (called by public Use) so this stays a test of the no-diagnostic field keep — not
        // of EDGE A removing a dead M and then sweeping the field as CS0169.
        const string source
            = "class C { private int _x; void M(){ _x += 1; } public void Use(){ M(); } }";

        Assert
            .DoesNotContain(
                ModelFor(
                    source)
                    .Compilation
                    .GetDiagnostics(),
                diagnostic => diagnostic
                    .Id is "CS0414"
                        or "CS0169");

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Field_Read_Only_By_A_Live_Method()
    {
        // EDGE A counterpart: `_x` is read only by `Helper`, but `Helper` IS live (called by the
        // public `Use`). The fixed-point loop must NOT remove `Helper` (so it never re-exposes
        // `_x`), and `_x` stays read → BOTH are kept. Pins that the cascade fires only when the
        // reader is itself dead, never on a live reader.
        const string source
            = """class C { private int _x; private int Helper(){ return _x; } public int Use(){ return Helper(); } }""";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "Helper",
                output);

        Assert
            .Contains(
                "_x",
                output);
    }

    [Fact]
    public void Keeps_A_Field_Whose_Name_Appears_In_Disabled_If_Text()
    {
        // `_x` is unused under the ACTIVE config (CS0169 fires) but its name appears in an
        // inactive #if branch the binder cannot see — keep it (the disabled branch may use it).
        const string source
            = "class C {\n#if FALSE\n int M() => _x;\n#endif\n private int _x; }";

        AssertEmitsCs0169(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Field_With_A_Custom_Attribute()
    {
        const string source
            = "class MyAttr : System.Attribute { } class C { [MyAttr] private int _x; }";

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Field_With_A_Known_Serialization_Attribute()
    {
        const string source
            = """namespace System.Text.Json.Serialization { class JsonIncludeAttribute : System.Attribute { } } class C { [System.Text.Json.Serialization.JsonInclude] private int _x; }""";

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Helper_Called_Only_From_A_Partial_Method_Implementation_Body()
    {
        // THE (b) BUILD-BREAK. `Helper` is called only from inside the body of a partial-method
        // IMPLEMENTATION, and the partial itself is called by a public method. The call edge
        // Helper←impl must attribute to the partial's CANONICAL node (the one anchored when `M()`
        // is called), so the live closure reaches Helper. Without canonicalizing the impl encloser
        // to that node, the edge is keyed under a never-live impl symbol and Helper is swept (then
        // the surviving `Helper()` call dangles — CS0103).
        const string source
            = """partial class C { partial void M(); public void P(){ M(); } partial void M(){ Helper(); } private void Helper(){} }""";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Live_Cluster_Reached_Transitively()
    {
        // Use() -> A() -> B(): the anchor Use() reaches A directly and B transitively. Keep both.
        const string source
            = """class C { private void A(){ B(); } private void B(){} public void Use(){ A(); } }""";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "void A",
                output);

        Assert
            .Contains(
                "void B",
                output);
    }

    [Fact]
    public void Keeps_A_Method_Named_In_The_Disabled_If_Text_Of_Another_File_Of_Its_Type()
    {
        // Only the other file of the partial type calls Secret, in a branch csf does not
        // compile: with NEVER defined that call must still find it.
        Assert
            .Contains(
                "string Secret()",
                RewriteDeclaringFileInTwoTreeWorkspace(
                    """partial class C { private string Secret() => "secret"; }""",
                    "partial class C { public void Run() {\n#if NEVER\n Secret();\n#endif\n } }"));
    }

    [Fact]
    public void Keeps_A_Method_Referenced_Only_By_A_Cref()
    {
        // <see cref="Helper"/> binds to the method when doc comments are parsed — a use.
        const string source
            = "class C {\n    /// <see cref=\"Helper\"/>\n    public void Doc(){}\n    private void Helper(){}\n}";

        Assert
            .Contains(
                "Helper",
                RewriteWithDocComments(
                    source));
    }

    [Fact]
    public void Keeps_A_Method_Referenced_Only_By_A_Method_Group()
    {
        // A method-group reference (`System.Action a = Helper;`) binds to the symbol — a use.
        const string source
            = """class C { private void Helper(){} public void Use(){ System.Action a = Helper; } }""";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Method_Referenced_Only_By_Nameof()
    {
        const string source
            = """class C { private void Helper(){} public string Use() => nameof(Helper); }""";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Method_Used_Only_By_A_Generated_Partial()
    {
        // #150: the only caller lives in a generated partial (a second tree). The whole-
        // compilation reachability sees the call and KEEPS the method in the declaring file.
        const string declaringSource
            = "partial class C { private void Helper(){} }";

        const string generatedSource
            = "partial class C { public void G(){ Helper(); } }";

        Assert
            .Contains(
                "Helper",
                RewriteDeclaringFileInTwoTreeWorkspace(
                    declaringSource,
                    generatedSource));
    }

    [Fact]
    public void Keeps_A_Method_Whose_Name_Appears_In_Disabled_If_Text()
    {
        // Helper is unreferenced under the ACTIVE config but its name appears in an inactive #if
        // branch the binder cannot see — keep it (the disabled branch may call it).
        const string source
            = "class C {\n#if FALSE\n void Q(){ Helper(); }\n#endif\n private void Helper(){} }";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Method_Whose_Name_Holds_A_Combining_Mark_And_Appears_In_Disabled_If_Text()
    {
        // A combining mark is part of a C# identifier but splits the guard's words, so such a
        // name is looked for in the text itself.
        const string source
            = "class C {\n#if FALSE\n void Q(){ Cafe\u0301(); }\n#endif\n private void Cafe\u0301(){} }";

        Assert
            .Contains(
                "void Cafe\u0301()",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Method_With_An_Attribute()
    {
        // A private [ModuleInitializer] method is never called yet must be KEPT — the runtime
        // invokes it by attribute. The attribute guard catches it before the dead verdict.
        const string source
            = """namespace System.Runtime.CompilerServices { class ModuleInitializerAttribute : System.Attribute { } } class C { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Init(){} }""";

        Assert
            .Contains(
                "Init",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Mutual_Recursion_Cycle_Reached_By_A_Public_Method()
    {
        // A() <-> B() form a cycle, and Use() (a live anchor) calls A(). The closure reaches A
        // directly and B through the cycle, so BOTH are live and kept — the cycle does not strand
        // the live anchor.
        const string source
            = """class C { private void A(){ B(); } private void B(){ A(); } public void Use(){ A(); } }""";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "void A",
                output);

        Assert
            .Contains(
                "void B",
                output);
    }

    [Fact]
    public void Keeps_A_Partial_Method_Declaration()
    {
        // A partial-method DECLARATION (`partial void P();`) with no implementation is structurally
        // special — never removed even though it has no body and no caller.
        const string source
            = "partial class C { partial void P(); }";

        Assert
            .Contains(
                "P",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Private_Field_Found_By_Name_Through_Reflection()
    {
        const string source
            = """
            using System.Reflection;
            static class Probe
            {
                private static string _secret = "found";
                private static string Dead = "dead";

                public static string Run()
                    => typeof(Probe).GetField("_secret", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as string ?? "missing";
            }
            """;

        AssertEmitsCs0414(
            source);

        AssertComputesTheSameWithoutDead(
            "found",
            source);
    }

    [Fact]
    public void Keeps_A_Private_Method_A_String_Of_Another_Compilation_Names()
    {
        // No string of this compilation names Secret; one in another project of the run does
        // (a test's GetMethod("Secret")). Secret and the helper only it calls stay, Dead goes;
        // without the run's strings Secret and Helper go too.
        const string source
            = """class C { private static string Secret() => Helper(); private static string Helper() => "found"; private static void Dead() { } public void Use() { } }""";

        var semanticModel
            = ModelFor(
                source);

        var kept
            = RewriteWithTheRunsStrings(
                semanticModel,
                () => new HashSet<string>(
                    StringComparer.Ordinal)
                {
                    "Secret",
                });

        Assert
            .Contains(
                "string Secret()",
                kept);

        Assert
            .Contains(
                "string Helper()",
                kept);

        Assert
            .DoesNotContain(
                "Dead",
                kept);

        var removed
            = RewriteWithTheRunsStrings(
                semanticModel,
                stringValuesOfTheRun: null);

        Assert
            .DoesNotContain(
                "Secret",
                removed);

        Assert
            .DoesNotContain(
                "Helper",
                removed);
    }

    private static string RewriteWithTheRunsStrings(
        SemanticModel semanticModel,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun)
        => new UnusedPrivateMemberRewriter(
            [
                semanticModel
            ],
            stringValuesOfTheRun: stringValuesOfTheRun,
            workspaceFullySound: true)
            .Visit(
                semanticModel
                    .SyntaxTree
                    .GetRoot())!
            .ToFullString();

    [Theory]
    [InlineData("\"Secret\"")]
    [InlineData("@\"Secret\"")]
    [InlineData("$\"Secret\"")]
    [InlineData("\"\"\"Secret\"\"\"")]
    public void Keeps_A_Private_Method_Found_By_Name_Through_Reflection(
        string name)
    {
        // Secret's only use is reflection by name, which no symbol reference shows. Dead,
        // named by nothing, is removed: the rule ran on the file.
        var source
            = $$"""
            using System.Reflection;
            static class Probe
            {
                public static string Run()
                    => typeof(Probe).GetMethod({{name}}, BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null) as string ?? "missing";

                private static string Secret() => "found";

                private static string Dead() => "dead";
            }
            """;

        AssertComputesTheSameWithoutDead(
            "found",
            source);
    }

    [Fact]
    public void Keeps_A_Private_Method_Named_By_An_Attribute_Argument()
    {
        // A test framework finds Cases through the attribute's string, as xunit's
        // [MemberData("Cases")] does.
        const string source
            = """
            using System;
            using System.Collections.Generic;
            sealed class MemberDataAttribute : Attribute { public MemberDataAttribute(string name) { } }
            public class Tests
            {
                [MemberData("Cases")]
                public void Check(int value) { }

                private static IEnumerable<object[]> Cases() { yield return new object[] { 1 }; }

                private static void Dead() { }
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "Cases()",
                rewritten);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);
    }

    [Fact]
    public void Keeps_A_Private_Method_Named_By_An_Unsafe_Accessor()
    {
        const string source
            = """
            using System.Runtime.CompilerServices;
            sealed class Vault
            {
                private string Secret() => "found";

                private string Dead() => "dead";
            }
            static class Probe
            {
                [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
                private static extern string CallSecret(Vault vault);

                public static string Run() => CallSecret(new Vault());
            }
            """;

        AssertComputesTheSameWithoutDead(
            "found",
            source);
    }

    [Fact]
    public void Keeps_A_Private_Method_Named_In_Another_File_Of_The_Compilation()
    {
        const string declaringSource
            = """class C { private static string Secret() => "found"; private static string Dead() => "dead"; }""";

        const string siblingSource
            = "static class Lookup { public static string Name = \"Secret\"; }";

        var rewritten
            = RewriteDeclaringFileInTwoTreeWorkspace(
                declaringSource,
                siblingSource);

        Assert
            .Contains(
                "Secret",
                rewritten);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);
    }

    [Fact]
    public void Keeps_A_Private_Method_With_A_Custom_Attribute()
    {
        const string source
            = """class MyAttr : System.Attribute { } class C { [MyAttr] private void Helper(){} }""";

        Assert
            .Contains(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Read_Field()
    {
        // `_x` is read by R() → no CS0169 → keep.
        const string source
            = "class C { private int _x; public int R() => _x; }";

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_A_Static_Main_Entry_Point()
    {
        // `static Main` is the syntactic entry-point guard even when csf compiles as a library.
        const string source
            = "class C { static void Main(){} }";

        Assert
            .Contains(
                "Main",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_An_Explicit_Interface_Implementation()
    {
        // `void IFoo.M(){}` reports DeclaredAccessibility==Private and MethodKind==
        // ExplicitInterfaceImplementation, so a naive shape gate would remove it. But a caller
        // `f.M()` binds to the INTERFACE member IFoo.M, not the concrete impl, so the impl is never
        // anchored and would be swept — leaving the class no longer implementing IFoo (CS0535).
        // The shape gate excludes explicit interface implementations, so it is KEPT even though it
        // is not called through the concrete type.
        const string source
            = """interface IFoo { void M(); } class C : IFoo { void IFoo.M(){} public void Use(IFoo f){ f.M(); } }""";

        Assert
            .Contains(
                "IFoo.M",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_An_Extern_Method()
    {
        const string source
            = """using System.Runtime.InteropServices; class C { [DllImport("x")] private static extern void P(); }""";

        Assert
            .Contains(
                "P",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_An_Operator()
    {
        // A user-defined operator is non-private and structurally special — never removed.
        const string source
            = "class C { public static C operator +(C a, C b) => a; }";

        Assert
            .Contains(
                "operator",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_An_Uncalled_Private_Partial_Method()
    {
        // An UNcalled partial method (both parts present) is dead by reachability, but a split
        // partial is a cross-file shape csf does not remove — both parts are excluded from removal
        // outright (spec §2.6 "no partial-method declarations"), so BOTH the definition and the
        // implementation survive.
        const string source
            = "partial class C { partial void M(); partial void M(){} public void Use(){} }";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "partial void M();",
                output);

        Assert
            .Contains(
                "void M(){",
                output);
    }

    [Fact]
    public void Keeps_Every_Private_Member_Of_An_Extension_Block()
    {
        const string source
            = """
            static class Ext
            {
                extension(int[] sequence)
                {
                    public int Total() => Hidden(sequence) + sequence.Inner();
                    private static int Hidden(int[] source) => source.Length;
                    private int Inner() => sequence.Length * 2;
                    private int NeverCalled() => 1;
                }
            }
            """;

        Assert
            .Empty(
                ModelFor(
                    source)
                    .Compilation
                    .GetDiagnostics()
                    .Where(
                        diagnostic => diagnostic
                            .Severity
                            == DiagnosticSeverity.Error));

        Assert
            .Equal(
                source,
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_Everything_When_The_Workspace_Is_Not_Sound()
    {
        // Same dead field, but the workspace is NOT sound — the rule no-ops entirely.
        const string source
            = "class C { private int _x; }";

        AssertEmitsCs0169(
            source);

        Assert
            .Contains(
                "_x",
                RewriteInUnsoundWorkspace(
                    source));
    }

    private static string RewriteInUnsoundWorkspace(
        string source)
        => RewriteWithSoundness(
            source: source,
            workspaceIsFullySound: false);

    [Fact]
    public void Keeps_The_Field_When_The_File_Has_An_Unrelated_Error()
    {
        // `Undefined` is CS0246 — HasErrors trips, so the CS0169 verdict on `_x` is not
        // trusted and nothing is removed (positive-proof floor).
        const string source
            = "class C { private int _x; Undefined _f; }";

        Assert
            .Contains(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Keeps_The_Other_Declarator_When_Only_One_Is_Dead()
    {
        // `private int _a, _b;` where only _b is read → only _a is CS0169. The declaration
        // survives carrying _b; _a is dropped.
        const string source
            = "class C { private int _a, _b; public int R() => _b; }";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_a",
                output);

        Assert
            .Contains(
                "_b",
                output);
    }

    [Fact]
    public void Keeps_What_A_Method_Found_By_Name_Calls()
    {
        // Secret is kept for its name, so the helper only it calls is live too.
        const string source
            = """
            using System.Reflection;
            static class Probe
            {
                public static string Run()
                    => typeof(Probe).GetMethod("Secret", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null) as string ?? "missing";

                private static string Secret() => Helper();

                private static string Helper() => "found";

                private static string Dead() => "dead";
            }
            """;

        AssertComputesTheSameWithoutDead(
            "found",
            source);
    }

    // The probe computes `expected` before and after the rewrite, which removed Dead: the rule
    // ran on the file and kept what the probe reaches by name.
    private static void AssertComputesTheSameWithoutDead(
        string expected,
        string source)
    {
        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        rewritten));

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);
    }

    [Fact]
    public void Keeps_What_A_Method_Named_In_Disabled_If_Text_Calls()
    {
        // Hidden is kept for the inactive branch that calls it, so Helper, which only Hidden
        // calls, must stay too: removing it left the kept Hidden calling nothing (CS0103).
        const string source
            = "class C {\n#if FALSE\n void Q(){ Hidden(); }\n#endif\n private void Hidden(){ Helper(); } private void Helper(){} }";

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "void Hidden()",
                rewritten);

        Assert
            .Contains(
                "void Helper()",
                rewritten);
    }

    [Fact]
    public void Relocates_A_Leading_Region_When_Removing_A_Dead_Field()
    {
        const string source
            = """
            class C
            {
                #region State
                private int _dead;
                #endregion
                public void Kept() { }
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_dead",
                rewritten);

        Assert
            .Contains(
                "#region State",
                rewritten);

        Assert
            .True(
                rewritten
                    .IndexOf(
                        "#region State",
                        StringComparison.Ordinal)
                    < rewritten
                        .IndexOf(
                            "#endregion",
                            StringComparison.Ordinal),
                "the relocated #region must still precede its #endregion");
    }

    [Fact]
    public void Relocates_A_Leading_Region_When_Removing_A_Dead_Method()
    {
        // #263: removing the member used to take its leading `#region` with it,
        // orphaning the `#endregion` on the next member (CS1038; caught by the
        // round-trip guard, leaving the file permanently unformatted). The
        // directive must survive the removal so the pairing stays balanced.
        const string source
            = """
            class C
            {
                #region Helpers
                private void Dead() { }
                #endregion
                public void Kept() { }
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);

        Assert
            .Contains(
                "#region Helpers",
                rewritten);

        Assert
            .True(
                rewritten
                    .IndexOf(
                        "#region Helpers",
                        StringComparison.Ordinal)
                    < rewritten
                        .IndexOf(
                            "#endregion",
                            StringComparison.Ordinal),
                "the relocated #region must still precede its #endregion");
    }

    [Fact]
    public void Relocates_A_Region_Onto_The_Close_Brace_When_The_Dead_Method_Is_Last()
    {
        const string source
            = """
            class C
            {
                public void Kept() { }
                #region Tail
                private void Dead() { }
                #endregion
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);

        Assert
            .Contains(
                "#region Tail",
                rewritten);

        Assert
            .True(
                rewritten
                    .IndexOf(
                        "#region Tail",
                        StringComparison.Ordinal)
                    < rewritten
                        .IndexOf(
                            "#endregion",
                            StringComparison.Ordinal),
                "the relocated #region must still precede its #endregion");
    }

    [Fact]
    public void Removes_A_Cs0414_Field_And_Its_In_File_Assignment_Statement()
    {
        // The canonical safe case: `_x` is assigned a literal in the ctor and never read. BOTH
        // the declaration AND the `_x = 5;` statement are deleted in the single file's rewrite.
        const string source
            = "class C { private int _x; C(){ _x = 5; } }";

        AssertEmitsCs0414(
            source);

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_x",
                output);

        // Non-vacuous: the assignment STATEMENT is gone, not just the declaration. (If only the
        // declarator were dropped the orphaned `_x = 5;` would dangle and `_x` would remain.)
        Assert
            .DoesNotContain(
                "= 5",
                output);
    }

    [Fact]
    public void Removes_A_Cs0414_Field_But_Keeps_The_Statements_Around_Its_Assignment()
    {
        // The assignment-statement removal is SURGICAL: only `_x = 5;` is dropped; the sibling
        // statements in the same block survive. Pins that VisitExpressionStatement keys on the
        // assignment's own span, not the whole block. The methods are PUBLIC so Slice 3's dead-
        // method removal leaves them alone — isolating the CS0414 assignment-surgery under test.
        const string source
            = """class C { private int _x; public void M(){ Keep1(); _x = 5; Keep2(); } public void Keep1(){} public void Keep2(){} }""";

        AssertEmitsCs0414(
            source);

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_x",
                output);

        Assert
            .Contains(
                "Keep1();",
                output);

        Assert
            .Contains(
                "Keep2();",
                output);
    }

    [Fact]
    public void Removes_A_Cs0414_Field_With_A_Side_Effect_Free_Initializer()
    {
        // An initializer (`= 5`) IS the assignment and IS the CS0414 trigger; it has no separate
        // statement, so dropping the declarator removes the write. The initializer RHS is pure.
        const string source
            = "class C { private int _x = 5; }";

        AssertEmitsCs0414(
            source);

        Assert
            .DoesNotContain(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Cs0414_Field_With_Multiple_In_File_Literal_Assignments()
    {
        // Two literal assignments (both raise/sustain CS0414, both side-effect-free) plus the
        // declaration are ALL removed in the one rewrite.
        const string source
            = "class C { private int _x; C(){ _x = 5; _x = 6; } }";

        AssertEmitsCs0414(
            source);

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_x",
                output);

        Assert
            .DoesNotContain(
                "= 5",
                output);

        Assert
            .DoesNotContain(
                "= 6",
                output);
    }

    // Pins non-vacuousness for the CS0414 (assigned-but-unread) cases: the COMPILATION
    // genuinely emits CS0414, so a "removed" assertion tests a real removal.
    private static void AssertEmitsCs0414(
        string source)
        => Assert
            .Contains(
                ModelFor(
                    source)
                    .Compilation
                    .GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS0414");

    [Fact]
    public void Removes_A_Dead_Method_And_The_Private_Field_It_Read_Only_In_One_Run()
    {
        // EDGE A — the same-file method->field cascade. `Helper` is dead (no live anchor) and is
        // the ONLY reader of `_x`. On the ORIGINAL compilation `_x` is read (by Helper) so it is
        // neither CS0169 nor CS0414; collecting field-deadness once, up front, would KEEP it and a
        // SECOND csf run would remove it (non-idempotent). The fixed-point loop re-binds after the
        // method removal and re-collects: with Helper gone, `_x` is now CS0169 and goes too — so
        // BOTH vanish in ONE run.
        const string source
            = """class C { private int _x; private int Helper(){ return _x; } public void Use(){} }""";

        var firstPass
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "Helper",
                firstPass);

        Assert
            .DoesNotContain(
                "_x",
                firstPass);

        // Idempotent: a second pass over the one-run output removes nothing more (--check stable).
        Assert
            .Equal(
                firstPass,
                RewriteInSoundWorkspace(
                    firstPass));
    }

    [Fact]
    public void Removes_A_Dead_Method_The_Disabled_If_Text_Does_Not_Name()
    {
        const string source
            = "class C {\n#if FALSE\n void Q(){ Hidden(); }\n#endif\n private void Hidden(){} private void Dead(){} }";

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "void Hidden()",
                rewritten);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);
    }

    [Fact]
    public void Removes_A_Dead_Method_When_The_Parameter_Has_Other_References()
    {
        // Negative control for the #308 veto: the parameter survives via the
        // public member, so the dead method removes as before.
        const string source
            = """
            class C(int shared)
            {
                public int P() => shared;
                private int Dead() => shared;
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "Dead",
                rewritten);
    }

    [Fact]
    public void Removes_A_Dead_Mutual_Recursion_Cycle()
    {
        // A() <-> B() reference each other but NEITHER is reachable from a live anchor (Use() calls
        // neither). A flat presence index would see each as "referenced by the other" and keep
        // both; the reachability closure has no live root reaching the cycle, so BOTH are dead and
        // removed in one pass.
        const string source
            = """class C { private void A(){ B(); } private void B(){ A(); } public void Use(){} }""";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "void A",
                output);

        Assert
            .DoesNotContain(
                "void B",
                output);
    }

    [Fact]
    public void Removes_A_Dead_Private_Field()
    {
        const string source
            = "class C { private int _x; }";

        AssertEmitsCs0169(
            source);

        Assert
            .DoesNotContain(
                "_x",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Dead_Private_Method()
    {
        // No reference anywhere -> the reachability index reports it dead -> removed.
        const string source
            = "class C { private void Helper(){} public void Use(){} }";

        Assert
            .DoesNotContain(
                "Helper",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Dead_Private_Method_A_String_Only_Resembles()
    {
        // A name is kept only for a string equal to it: not another case, not a longer text,
        // not an interpolated string with a hole.
        const string source
            = """
            class C
            {
                private static string Secret() => "found";

                public static string Use(int count) => "secret" + "Secret()" + $"Secret{count}";
            }
            """;

        Assert
            .DoesNotContain(
                "string Secret",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Dead_Private_Method_In_A_Partial_When_No_Cross_File_User()
    {
        // The CONVERSE of the generated-partial keep: the sibling partial does NOT use Helper, so
        // it is dead across the whole compilation and removed from the declaring file. Pins the
        // generated-partial keep as non-vacuous.
        const string declaringSource
            = "partial class C { private void Helper(){} }";

        const string siblingSource
            = "partial class C { public void G(){} }";

        Assert
            .DoesNotContain(
                "Helper",
                RewriteDeclaringFileInTwoTreeWorkspace(
                    declaringSource,
                    siblingSource));
    }

    // Runs the rewriter against the DECLARING tree of a two-tree compilation (the declaring file
    // at "/proj/Declaring.cs", the sibling partial at "/proj/C.Other.cs"), as production does
    // when formatting the file that declares the field. Returns the rewritten declaring file.
    private static string RewriteDeclaringFileInTwoTreeWorkspace(
        string declaringSource,
        string siblingSource)
    {
        var (
            compilation,
            declaringTree)
            = TwoTreeCompilation(
                declaringSource,
                siblingSource);

        var semanticModel
            = compilation
                .GetSemanticModel(
                    declaringTree);

        return new UnusedPrivateMemberRewriter(
            semanticModel,
            workspaceFullySound: true)
            .Visit(
                declaringTree
                    .GetRoot())!
            .ToFullString();
    }

    private static (CSharpCompilation Compilation, SyntaxTree DeclaringTree) TwoTreeCompilation(
        string declaringSource,
        string siblingSource)
    {
        var declaringTree
            = CSharpSyntaxTree
                .ParseText(
                    declaringSource,
                    path: "/proj/Declaring.cs");

        var siblingTree
            = CSharpSyntaxTree
                .ParseText(
                    siblingSource,
                    path: "/proj/C.Other.cs");

        return (
            CSharpCompilation
                .Create(
                    assemblyName: "TwoTreeProbe",
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary),
                    references: [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    syntaxTrees: [
                        declaringTree,
                        siblingTree
                    ]),
            declaringTree);
    }

    [Fact]
    public void Removes_A_Dead_Private_Method_Of_A_Union()
    {
        const string source
            = """union Pet(int, string) { private int Dead() => 1; private int Live() => 2; public int Use() => Live(); }""";

        Assert
            .Equal(
                """union Pet(int, string) { private int Live() => 2; public int Use() => Live(); }""",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Method_Whose_Name_The_Disabled_If_Text_Holds_Only_Inside_A_Longer_Word()
    {
        const string source
            = "class C {\n#if FALSE\n void Q(){ HelperX(); }\n#endif\n private void Helper(){} }";

        Assert
            .DoesNotContain(
                "void Helper()",
                RewriteInSoundWorkspace(
                    source));
    }

    [Fact]
    public void Removes_A_Whole_Dead_Cluster_In_One_Pass()
    {
        // A() calls B(); neither is reachable from any live anchor. The reachability closure marks
        // BOTH dead, so the single VisitMethodDeclaration traversal removes both — a flat presence
        // index would keep B (it is "called by A").
        const string source
            = "class C { private void A(){ B(); } private void B(){} public void Use(){} }";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "A(",
                output);

        Assert
            .DoesNotContain(
                "B(",
                output);

        Assert
            .DoesNotContain(
                "void A",
                output);

        Assert
            .DoesNotContain(
                "void B",
                output);
    }

    [Fact]
    public void Removes_Only_The_Unused_Overload()
    {
        // M(int) is called; M(string) is not. Distinct symbols, so only the string overload is
        // removed.
        const string source
            = """class C { private void M(int x){} private void M(string s){} public void Use(){ M(1); } }""";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "int x",
                output);

        Assert
            .DoesNotContain(
                "string s",
                output);
    }

    [Fact]
    public void Removing_A_Dead_Cluster_Is_Idempotent()
    {
        // The whole cluster goes in ONE run; a second pass over the cleaned output is byte-
        // identical (nothing left to remove). Proves --check stability for the cluster case.
        const string source
            = "class C { private void A(){ B(); } private void B(){} public void Use(){} }";

        var firstPass
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Equal(
                firstPass,
                RewriteInSoundWorkspace(
                    firstPass));
    }

    [Fact]
    public void Removing_A_Field_Takes_Its_Doc_Comment_And_Leaves_No_Double_Blank_Line()
    {
        // The field's own leading /// doc-comment goes with it; the surviving members keep
        // clean spacing (no stranded comment, no double blank line).
        const string source
            = "class C\n{\n    /// <summary>dead</summary>\n    private int _x;\n\n    public int Y;\n}";

        var output
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_x",
                output);

        Assert
            .DoesNotContain(
                "dead",
                output);

        Assert
            .DoesNotContain(
                "\n\n\n",
                output);

        Assert
            .Contains(
                "public int Y;",
                output);
    }

    [Fact]
    public void Removing_A_Method_Takes_Its_Doc_Comment_And_Leaves_No_Double_Blank_Line()
    {
        // The dead method's own leading /// doc-comment goes with it; the surviving members keep
        // clean spacing (no stranded comment, no double blank line).
        const string source
            = "class C\n{\n    /// <summary>dead</summary>\n    private void Helper(){}\n\n    public int Y;\n}";

        var output
            = RewriteWithDocComments(
                source);

        Assert
            .DoesNotContain(
                "Helper",
                output);

        Assert
            .DoesNotContain(
                "dead",
                output);

        Assert
            .DoesNotContain(
                "\n\n\n",
                output);

        Assert
            .Contains(
                "public int Y;",
                output);
    }

    // The default ModelFor strips doc comments, so a <see cref="..."/> never binds. This parses
    // with doc-comment mode on so the cref-keep test exercises a real cref binding.
    private static string RewriteWithDocComments(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source,
                    options: new CSharpParseOptions()
                        .WithDocumentationMode(
                            DocumentationMode.Parse));

        var semanticModel
            = CSharpCompilation
                .Create(
                    assemblyName: "DocCommentProbe",
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary),
                    references: [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    syntaxTrees: [
                        syntaxTree
                    ])
                .GetSemanticModel(
                    syntaxTree);

        return new UnusedPrivateMemberRewriter(
            semanticModel,
            workspaceFullySound: true)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Removing_Multiple_Dead_Fields_Is_Idempotent()
    {
        // Two unrelated dead fields are both removed in one VisitFieldDeclaration traversal;
        // re-running on the output removes nothing more (the survivor is used). Field removal
        // is single-pass convergent — removing _a never makes _b newly-dead — so the pipeline's
        // single linear pass (no fixed-point loop) suffices for Slice 1. (Cross-method dead
        // clusters that DO cascade are a Slice 3 / method concern.)
        const string source
            = "class C { private int _a; private int _b; public int R() => 0; }";

        var firstPass
            = RewriteInSoundWorkspace(
                source);

        Assert
            .DoesNotContain(
                "_a",
                firstPass);

        Assert
            .DoesNotContain(
                "_b",
                firstPass);

        // Idempotent: a second pass over the already-cleaned output is a no-op.
        Assert
            .Equal(
                firstPass,
                RewriteInSoundWorkspace(
                    firstPass));
    }

    [Fact]
    public void Single_Model_List_Removes_A_Genuinely_Dead_Field()
    {
        // A 1-element model list (single-TFM project / single-file mode) must be byte-identical to
        // the single-model ctor: a genuinely-dead field is still removed. Built through the explicit
        // IReadOnlyList<SemanticModel> ctor with one element to exercise the list overload.
        const string source
            = "class C { private int _x; }";

        AssertEmitsCs0169(
            source);

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var output
            = new UnusedPrivateMemberRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                },
                workspaceFullySound: true)
                .Visit(
                    syntaxTree
                        .GetRoot())!
                .ToFullString();

        Assert
            .DoesNotContain(
                "_x",
                output);
    }

    // Pins non-vacuousness: the COMPILATION genuinely emits CS0169 for the dead field, so a
    // "removed" assertion tests a real removal. CS0169 is a whole-compilation diagnostic
    // (Compilation.GetDiagnostics), not a per-tree SemanticModel.GetDiagnostics one — the
    // exact distinction the rewriter relies on.
    private static void AssertEmitsCs0169(
        string source)
        => Assert
            .Contains(
                ModelFor(
                    source)
                    .Compilation
                    .GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS0169");

    [Fact]
    public void Single_Model_List_Removes_A_Genuinely_Dead_Method()
    {
        // The method counterpart: a 1-element model list (single-TFM project / single-file mode)
        // still removes a genuinely-dead private method through the reachability path — proving the
        // conservative multi-TFM gate suppresses removal ONLY when the list has more than one model,
        // never for the common single-TFM case.
        const string source
            = "class C { private void Helper(){} public void Use(){} }";

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var output
            = new UnusedPrivateMemberRewriter(
                new List<SemanticModel>
                {
                    semanticModel
                },
                workspaceFullySound: true)
                .Visit(
                    syntaxTree
                        .GetRoot())!
                .ToFullString();

        Assert
            .DoesNotContain(
                "Helper",
                output);
    }

    [Fact]
    public void Vetoes_A_Removal_That_Would_Orphan_A_Primary_Constructor_Parameter()
    {
        // #308: the dead method holds the LAST reference to a primary-ctor
        // parameter; removing it would mint CS9113 (a build break under
        // warnings-as-errors). Safe false-negative: the member stays.
        const string source
            = """
            class C(int used, int lastRef)
            {
                public int P() => used;
                private int Dead() => lastRef;
            }
            """;

        var rewritten
            = RewriteInSoundWorkspace(
                source);

        Assert
            .Contains(
                "Dead",
                rewritten);
    }

    private static string RewriteInSoundWorkspace(
        string source)
        => RewriteWithSoundness(
            source: source,
            workspaceIsFullySound: true);

    private static string RewriteWithSoundness(
        string source,
        bool workspaceIsFullySound)
    {
        var semanticModel
            = ModelFor(
                source);

        return new UnusedPrivateMemberRewriter(
            semanticModel,
            workspaceIsFullySound)
            .Visit(
                semanticModel
                    .SyntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    private static SemanticModel ModelFor(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        return CSharpCompilation
            .Create(
                assemblyName: "UnusedFieldProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference
                        .CreateFromFile(
                            typeof(object)
                                .Assembly
                                .Location)
                ],
                syntaxTrees: [
                    syntaxTree
                ])
            .GetSemanticModel(
                syntaxTree);
    }
}
