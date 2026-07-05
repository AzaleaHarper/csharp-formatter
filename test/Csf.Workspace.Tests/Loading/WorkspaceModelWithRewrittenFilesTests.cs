using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// #283: the whole-set parameter reorder rewrites declarations in one file and call sites in
/// another, but the published <see cref="WorkspaceModel"/> used to keep the PRE-reorder trees —
/// so a per-file semantic model bound via <c>ReplaceSyntaxTree</c> of the CURRENT file only saw
/// its post-reorder call sites against a sibling's stale declaration. The call then failed to
/// bind, nullable analysis never mapped the arguments, and the <c>redundant_null_forgiving</c>
/// strip-diff "proved" a load-bearing <c>!</c> redundant against a broken compilation (the id
/// <c>_state.Email!</c> regression). <see cref="WorkspaceModel.WithRewrittenFiles"/> folds the
/// pre-pass rewrites back into every compilation so the published workspace is consistently
/// post-reorder.
/// </summary>
public sealed class WorkspaceModelWithRewrittenFilesTests
{
    private const string CalleePath
        = "/repo/Callee.cs";

    private const string CalleeRewrittenSource
        = "class Callee { public static void Accept(string value, int n) { } }";

    private const string CalleeSource
        = "class Callee { public static void Accept(int n, string value) { } }";

    private const string CallerPath
        = "/repo/Caller.cs";

    private const string CallerSource
        = """class Caller { void M() { Callee.Accept(1, "x"); } }""";

    [Fact]
    public void Empty_Rewrites_Return_The_Same_Model_Instance()
    {
        var workspaceModel
            = TwoTfmWorkspace();

        Assert.Same(
            workspaceModel,
            workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>()));
    }

    // Two (project, TFM) compilations both parsing Caller.cs + Callee.cs; the second TFM is the
    // approximate host-fallback one so the fidelity flag's survival is observable.
    private static WorkspaceModel TwoTfmWorkspace()
        => new(
            Compilations: [
                CompilationFor(
                    "net9.0",
                    referencesAreApproximate: false),
                CompilationFor(
                    "netstandard2.0",
                    referencesAreApproximate: true),
            ],
            FormattingScope: [],
            Universe: []);

    private static ProjectCompilation CompilationFor(
        string moniker,
        bool referencesAreApproximate)
        => ProjectCompilationFactory.Of(FileSetCompilation.Create([CSharpSyntaxTree.ParseText(CallerSource, path: CallerPath), CSharpSyntaxTree.ParseText(CalleeSource, path: CalleePath), ]), "/repo/P.csproj", new TargetFramework(moniker), referencesAreApproximate);

    [Fact]
    public void Preserves_The_Compilation_Shape_And_Reference_Fidelity()
    {
        var workspaceModel
            = TwoTfmWorkspace()
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CalleePath] = CalleeRewrittenSource,
                    });

        Assert.Equal(
            2,
            workspaceModel
                .Compilations
                .Count);

        // The second fixture TFM is the APPROXIMATE one — the fold must carry the fidelity
        // flag over, or the host-fallback floor would silently disengage post-reorder.
        Assert.False(
            workspaceModel
                .Compilations[0]
                .ReferencesAreApproximate);

        Assert.True(
            workspaceModel
                .Compilations[1]
                .ReferencesAreApproximate);

        Assert.Equal(
            "net9.0",
            workspaceModel
                .Compilations[0]
                .TargetFramework
                .Moniker);
    }

    [Fact]
    public void Replaces_The_Rewritten_Tree_In_Every_Compilation_And_Keeps_Other_Trees()
    {
        var workspaceModel
            = TwoTfmWorkspace()
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CalleePath] = CalleeRewrittenSource,
                    });

        foreach (var projectCompilation in workspaceModel.Compilations)
        {
            Assert.Equal(
                CalleeRewrittenSource,
                projectCompilation
                    .SyntaxTreeFor(
                        CalleePath)!
                    .GetText()
                    .ToString());

            Assert.Equal(
                CallerSource,
                projectCompilation
                    .SyntaxTreeFor(
                        CallerPath)!
                    .GetText()
                    .ToString());
        }
    }

    [Fact]
    public void Replacing_After_A_Tree_Lookup_Still_Serves_The_New_Tree()
    {
        // ProjectCompilation memoises its path->tree index lazily. The fold must construct
        // FRESH instances (not record `with` copies, which would clone the primed cache and
        // keep serving the replaced trees).
        var workspaceModel
            = TwoTfmWorkspace();

        // Prime the lazy caches on the ORIGINAL model before folding.
        _
            = workspaceModel
                .Compilations[0]
                .SyntaxTreeFor(
                    CalleePath);

        _
            = workspaceModel
                .ProjectCompilationsContaining(
                    CalleePath);

        var rewritten
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CalleePath] = CalleeRewrittenSource,
                    });

        Assert.Equal(
            CalleeRewrittenSource,
            rewritten
                .Compilations[0]
                .SyntaxTreeFor(
                    CalleePath)!
                .GetText()
                .ToString());

        Assert.Equal(
            2,
            rewritten
                .ProjectCompilationsContaining(
                    CalleePath)
                .Count);
    }

    [Fact]
    public void Rewritten_Tree_Keeps_Its_Path_And_Parse_Options()
    {
        var originalOptions
            = TwoTfmWorkspace()
                .Compilations[0]
                .SyntaxTreeFor(
                    CalleePath)!
                .Options;

        var rewrittenTree
            = TwoTfmWorkspace()
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CalleePath] = CalleeRewrittenSource,
                    })
                .Compilations[0]
                .SyntaxTreeFor(
                    CalleePath)!;

        Assert.Equal(
            CalleePath,
            rewrittenTree
                .FilePath);

        Assert.Equal(
            originalOptions,
            rewrittenTree
                .Options);
    }
}
