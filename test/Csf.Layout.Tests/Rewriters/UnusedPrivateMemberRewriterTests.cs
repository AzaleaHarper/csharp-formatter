using Csf.Layout.Rewriters.Semantic;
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
    public void Keeps_A_Field_Whose_Name_Appears_In_Disabled_If_Text()
    {
        // `_x` is unused under the ACTIVE config (CS0169 fires) but its name appears in an
        // inactive #if branch the binder cannot see — keep it (the disabled branch may use it).
        const string source
            = "class C {\n#if FALSE\n int M() => _x;\n#endif\n private int _x; }";

        AssertEmitsCs0169(
            source);

        Assert.Contains(
            "_x",
            RewriteInSoundWorkspace(
                source));
    }

    // Pins non-vacuousness: the COMPILATION genuinely emits CS0169 for the dead field, so a
    // "removed" assertion tests a real removal. CS0169 is a whole-compilation diagnostic
    // (Compilation.GetDiagnostics), not a per-tree SemanticModel.GetDiagnostics one — the
    // exact distinction the rewriter relies on.
    private static void AssertEmitsCs0169(
        string source)
        => Assert.Contains(ModelFor(source).Compilation.GetDiagnostics(), diagnostic => diagnostic.Id == "CS0169");

    private static SemanticModel ModelFor(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        return CSharpCompilation
            .Create(
                assemblyName: "UnusedFieldProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference.CreateFromFile(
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

    private static string RewriteInSoundWorkspace(
        string source)
        => RewriteWithSoundness(source: source, workspaceIsFullySound: true);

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

    [Fact]
    public void Keeps_A_Field_With_A_Custom_Attribute()
    {
        const string source
            = "class MyAttr : System.Attribute { } class C { [MyAttr] private int _x; }";

        Assert.Contains(
            "_x",
            RewriteInSoundWorkspace(
                source));
    }

    [Fact]
    public void Keeps_A_Field_With_A_Known_Serialization_Attribute()
    {
        const string source
            = """namespace System.Text.Json.Serialization { class JsonIncludeAttribute : System.Attribute { } } class C { [System.Text.Json.Serialization.JsonInclude] private int _x; }""";

        Assert.Contains(
            "_x",
            RewriteInSoundWorkspace(
                source));
    }

    [Fact]
    public void Keeps_A_Read_Field()
    {
        // `_x` is read by R() → no CS0169 → keep.
        const string source
            = "class C { private int _x; public int R() => _x; }";

        Assert.Contains(
            "_x",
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

        Assert.Contains(
            "_x",
            RewriteInUnsoundWorkspace(
                source));
    }

    private static string RewriteInUnsoundWorkspace(
        string source)
        => RewriteWithSoundness(source: source, workspaceIsFullySound: false);

    [Fact]
    public void Keeps_The_Field_When_The_File_Has_An_Unrelated_Error()
    {
        // `Undefined` is CS0246 — HasErrors trips, so the CS0169 verdict on `_x` is not
        // trusted and nothing is removed (positive-proof floor).
        const string source
            = "class C { private int _x; Undefined _f; }";

        Assert.Contains(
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

        Assert.DoesNotContain(
            "_a",
            output);

        Assert.Contains(
            "_b",
            output);
    }

    [Fact]
    public void Removes_A_Dead_Private_Field()
    {
        const string source
            = "class C { private int _x; }";

        AssertEmitsCs0169(
            source);

        Assert.DoesNotContain(
            "_x",
            RewriteInSoundWorkspace(
                source));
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

        Assert.DoesNotContain(
            "_x",
            output);

        Assert.DoesNotContain(
            "dead",
            output);

        Assert.DoesNotContain(
            "\n\n\n",
            output);

        Assert.Contains(
            "public int Y;",
            output);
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

        Assert.DoesNotContain(
            "_a",
            firstPass);

        Assert.DoesNotContain(
            "_b",
            firstPass);

        // Idempotent: a second pass over the already-cleaned output is a no-op.
        Assert.Equal(
            firstPass,
            RewriteInSoundWorkspace(
                firstPass));
    }
}
