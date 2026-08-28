using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="ProjectDeadCandidateAnalysis"/> — the once-per-project analysis that
/// lets <c>unused_private_member</c> SHORT-CIRCUIT files holding no removal candidate (turning the
/// rule's per-file whole-compilation cost from O(files²) into O(files)). The set must be a SOUND
/// SUPERSET: a file the rule could touch is NEVER absent (else a real removal is silently skipped),
/// while a file with nothing removable is absent (the perf win). The per-member safety floor only
/// ever shrinks what is removed, so a raw signal — a CS0169/CS0414 field or a reachability-dead
/// private method — is enough to keep a file in the set.
/// </summary>
public sealed class ProjectDeadCandidateAnalysisTests
{
    [Fact]
    public void A_File_Whose_Private_Method_Is_Live_Is_Not_A_Candidate()
    {
        var filesWithDeadCandidates
            = AnalyzeSingleFile(
                "live-only.cs",
                "class C { private void Used(){} public void P(){ Used(); } }");

        Assert
            .DoesNotContain(
                "live-only.cs",
                filesWithDeadCandidates);
    }

    private static IReadOnlySet<string> AnalyzeSingleFile(
        string path,
        string source)
        => ProjectDeadCandidateAnalysis
            .FilesWithDeadCandidates(
                CompilationOf(
                    ParseFile(
                        path,
                        source)));

    private static CSharpCompilation CompilationOf(
        params SyntaxTree[] syntaxTrees)
        => CSharpCompilation
            .Create(
                assemblyName: "DeadCandidateProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference
                        .CreateFromFile(
                            typeof(object)
                                .Assembly
                                .Location)
                ],
                syntaxTrees: syntaxTrees);

    private static SyntaxTree ParseFile(
        string path,
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source,
                path: path);

    [Fact]
    public void A_File_With_A_CS0169_Unused_Field_Is_A_Candidate()
    {
        var filesWithDeadCandidates
            = AnalyzeSingleFile(
                "unused-field.cs",
                "class C { private int _unused; }");

        Assert
            .Contains(
                "unused-field.cs",
                filesWithDeadCandidates);
    }

    [Fact]
    public void A_File_With_A_Dead_Private_Method_Is_A_Candidate()
    {
        var filesWithDeadCandidates
            = AnalyzeSingleFile(
                "dead-method.cs",
                "class C { private void Unused(){} public void P(){} }");

        Assert
            .Contains(
                "dead-method.cs",
                filesWithDeadCandidates);
    }

    [Fact]
    public void A_Method_Live_Only_Via_A_Sibling_File_Is_Not_A_Candidate()
    {
        // Cross-file liveness: Helper is called only from a sibling partial. A per-file view would
        // miss the use and flag Helper dead; the whole-compilation reachability sees it, so neither
        // file is a candidate.
        var declaringTree
            = ParseFile(
                "declares.cs",
                "partial class C { private void Helper(){} }");

        var usingTree
            = ParseFile(
                "uses.cs",
                "partial class C { public void P(){ Helper(); } }");

        var filesWithDeadCandidates
            = ProjectDeadCandidateAnalysis
                .FilesWithDeadCandidates(
                    CompilationOf(
                        declaringTree,
                        usingTree));

        Assert
            .Empty(
                filesWithDeadCandidates);
    }

    [Fact]
    public void An_Attribute_Protected_Dead_Method_Is_Not_A_Candidate()
    {
        // [Obsolete] is a known-but-not-reflection attribute; the rule's IsProtectedByAttribute keeps
        // ANY attributed private member, so the analysis excludes it — the rule would not remove it.
        var filesWithDeadCandidates
            = AnalyzeSingleFile(
                "attributed.cs",
                "class C { [System.Obsolete] private void Unused(){} }");

        Assert
            .DoesNotContain(
                "attributed.cs",
                filesWithDeadCandidates);
    }

    [Fact]
    public void Only_The_File_Holding_The_Dead_Member_Is_A_Candidate()
    {
        var deadTree
            = ParseFile(
                "has-dead.cs",
                "partial class C { private void Unused(){} }");

        var liveTree
            = ParseFile(
                "all-live.cs",
                "partial class C { public void P(){} }");

        var filesWithDeadCandidates
            = ProjectDeadCandidateAnalysis
                .FilesWithDeadCandidates(
                    CompilationOf(
                        deadTree,
                        liveTree));

        Assert
            .Contains(
                "has-dead.cs",
                filesWithDeadCandidates);

        Assert
            .DoesNotContain(
                "all-live.cs",
                filesWithDeadCandidates);
    }
}
