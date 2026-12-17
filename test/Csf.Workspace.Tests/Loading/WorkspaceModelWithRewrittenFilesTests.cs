using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// #283: the whole-set parameter reorder rewrites declarations in one file and call sites in
/// another, but the published <see cref="WorkspaceModel"/> used to keep the PRE-reorder trees —
/// so a per-file semantic model bound via <c>ReplaceSyntaxTree</c> of the CURRENT file only saw
/// its post-reorder call sites against a sibling's stale declaration. The call then failed to
/// bind, nullable analysis never mapped the arguments, and the <c>redundant_null_forgiving</c>
/// strip-diff "proved" a load-bearing <c>!</c> redundant against a broken compilation (the corpus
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

    private const string CallerRewrittenSource
        = """class Caller { void M() { Callee.Accept("x", 1); } }""";

    private const string CallerSource
        = """class Caller { void M() { Callee.Accept(1, "x"); } }""";

    private const string UnrelatedPath
        = "/repo/C/Unrelated.cs";

    private const string UnrelatedSource
        = "class Unrelated { }";

    private const string UtilCallerPath
        = "/repo/A/Program.cs";

    private const string UtilCallerRewrittenSource
        = """class Program { static void Run() { Util.M("x", 1); } }""";

    private const string UtilCallerSource
        = """class Program { static void Run() { Util.M(1, "x"); } }""";

    private const string UtilPath
        = "/repo/B/Util.cs";

    private const string UtilRewrittenSource
        = "public static class Util { public static void M(string beta, int alpha) { } }";

    private const string UtilSource
        = "public static class Util { public static void M(int alpha, string beta) { } }";

    [Fact]
    public void Empty_Rewrites_Return_The_Same_Model_Instance()
    {
        var workspaceModel
            = TwoTfmWorkspace();

        Assert
            .Same(
                workspaceModel,
                workspaceModel
                    .WithRewrittenFiles(
                        new Dictionary<string, string>()));
    }

    [Fact]
    public void Keeps_Projects_Outside_The_Reverse_Cone_Reference_Identical()
    {
        // C neither parses a rewritten file nor references (transitively) a project that does,
        // so the fold must return C's ORIGINAL ProjectCompilation object — rebuilding it would
        // throw away warm Roslyn caches on the pre-pass hot path.
        var workspaceModel
            = CrossProjectWorkspace();

        var rewritten
            = workspaceModel
                .WithRewrittenFiles(
                    ReorderRewrites());

        Assert
            .Same(
                workspaceModel
                    .Compilations[2],
                rewritten
                    .Compilations[2]);
    }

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

        Assert
            .Equal(
                2,
                workspaceModel
                    .Compilations
                    .Count);

        // The second fixture TFM is the APPROXIMATE one — the fold must carry the fidelity
        // flag over, or the host-fallback floor would silently disengage post-reorder.
        Assert
            .False(
                workspaceModel
                    .Compilations[0]
                    .ReferencesAreApproximate);

        Assert
            .True(
                workspaceModel
                    .Compilations[1]
                    .ReferencesAreApproximate);

        Assert
            .Equal(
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

        foreach (var projectCompilation in workspaceModel
            .Compilations)
        {
            Assert
                .Equal(
                    CalleeRewrittenSource,
                    projectCompilation
                        .SyntaxTreeFor(
                            CalleePath)!
                        .GetText()
                        .ToString());

            Assert
                .Equal(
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

        Assert
            .Equal(
                CalleeRewrittenSource,
                rewritten
                    .Compilations[0]
                    .SyntaxTreeFor(
                        CalleePath)!
                    .GetText()
                    .ToString());

        Assert
            .Equal(
                2,
                rewritten
                    .ProjectCompilationsContaining(
                        CalleePath)
                    .Count);
    }

    [Fact]
    public void Repoints_In_Set_References_So_A_Referrers_Rewritten_Call_Sites_Bind()
    {
        // #288: the whole-set reorder rewrites B's declaration and A's call site together, but
        // A's reference to B is a load-time CompilationReference SNAPSHOT of B's pre-reorder
        // compilation object. Folding B's new tree into B's OWN compilation does not update
        // that snapshot — A's post-reorder call would keep binding against the pre-reorder M
        // and error, sending the semantic rules down their conservative paths on the first
        // run only (the 15-file second-run drift). The fold must re-point A at rebuilt B.
        var workspaceModel
            = CrossProjectWorkspace()
                .WithRewrittenFiles(
                    ReorderRewrites());

        Assert
            .Empty(
                workspaceModel
                    .Compilations[0]
                    .Compilation
                    .GetDiagnostics()
                    .Where(
                        diagnostic => diagnostic
                            .Severity
                            == DiagnosticSeverity.Error));
    }

    // Three (project, TFM) compilations wired the way ProjectLoader wires an in-set project
    // reference: A references B via a CompilationReference snapshot of B's compilation object
    // (ProjectLoader.AddProjectReference's ToMetadataReference()); C is unrelated to both.
    private static WorkspaceModel CrossProjectWorkspace()
    {
        var utilCompilation
            = CSharpCompilation
                .Create(
                    "B",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                UtilSource,
                                path: UtilPath)
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var utilCallerCompilation
            = CSharpCompilation
                .Create(
                    "A",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                UtilCallerSource,
                                path: UtilCallerPath)
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References
                        .Append(
                            utilCompilation
                                .ToMetadataReference()),
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var unrelatedCompilation
            = CSharpCompilation
                .Create(
                    "C",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                UnrelatedSource,
                                path: UnrelatedPath)
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        return new WorkspaceModel(
            Compilations: [
                ProjectCompilationFactory
                    .Of(
                        utilCallerCompilation,
                        "/repo/A/A.csproj",
                        new TargetFramework(
                            "net9.0")),
                ProjectCompilationFactory
                    .Of(
                        utilCompilation,
                        "/repo/B/B.csproj",
                        new TargetFramework(
                            "net9.0")),
                ProjectCompilationFactory
                    .Of(
                        unrelatedCompilation,
                        "/repo/C/C.csproj",
                        new TargetFramework(
                            "net9.0")),
            ],
            FormattingScope: [],
            Universe: []);
    }

    // The two halves of one simulated parameter reorder: B's M(int alpha, string beta)
    // becomes M(string beta, int alpha) and A's call site is rewritten to match.
    private static Dictionary<string, string> ReorderRewrites()
        => new()
        {
            [UtilCallerPath] = UtilCallerRewrittenSource,
            [UtilPath] = UtilRewrittenSource,
        };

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

        Assert
            .Equal(
                CalleePath,
                rewrittenTree
                    .FilePath);

        Assert
            .Equal(
                originalOptions,
                rewrittenTree
                    .Options);
    }

    [Fact]
    public void Same_Project_Declaration_And_Call_Rewrites_Still_Bind()
    {
        // The #283 control: a declaration + call-site reorder folded within ONE project must
        // keep binding cleanly (no cross-project re-wiring involved).
        var workspaceModel
            = TwoTfmWorkspace()
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CalleePath] = CalleeRewrittenSource,
                        [CallerPath] = CallerRewrittenSource,
                    });

        Assert
            .Empty(
                workspaceModel
                    .Compilations[0]
                    .Compilation
                    .GetDiagnostics()
                    .Where(
                        diagnostic => diagnostic
                            .Severity
                            == DiagnosticSeverity.Error));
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
        => ProjectCompilationFactory
            .Of(
                FileSetCompilation
                    .Create(
                        [
                            CSharpSyntaxTree
                                .ParseText(
                                    CallerSource,
                                    path: CallerPath),
                            CSharpSyntaxTree
                                .ParseText(
                                    CalleeSource,
                                    path: CalleePath),
                        ]),
                "/repo/P.csproj",
                new TargetFramework(
                    moniker),
                referencesAreApproximate);
}
