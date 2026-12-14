using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// #283 pipeline-level regression: the whole-set parameter reorder rewrites a callee's
/// declaration in one file and its call sites in another, then the per-file semantic rules run
/// on the POST-reorder text with a model bound via
/// <see cref="SemanticModelProvider.ForSingleTree(SyntaxTree)"/> — which swaps ONLY the file
/// under format into the published workspace compilation. When the published workspace still
/// carried the PRE-reorder sibling trees, the rewritten call failed to bind against the stale
/// declaration, nullable analysis never mapped the arguments, and the strip-diff removed a
/// load-bearing <c>!</c> (the corpus <c>_state.Email!</c> regression). These tests pin BOTH fix
/// layers through the production bind path: the pre-pass now publishes a workspace with the
/// reorder rewrites folded in (<see cref="WorkspaceModel.WithRewrittenFiles"/>), and the
/// rewriter's error veto keeps every reference-type <c>!</c> in a file that does not bind
/// cleanly.
/// </summary>
[Collection("ActiveWorkspace")]
public sealed class RedundantNullForgivingReorderInteractionTests
{
    private const string CalleePath
        = "/repo/Callee.cs";

    // The callee AFTER the reorder pass alphabetized its parameters: (string value, int n).
    private const string CalleeReorderedSource
        = "#nullable enable\nclass Callee { public static void Accept(string value, int n) { } }";

    // The callee as loaded from disk, BEFORE the reorder pass: (int n, string value).
    private const string CalleeSource
        = "#nullable enable\nclass Callee { public static void Accept(int n, string value) { } }";

    private const string CallerPath
        = "/repo/Caller.cs";

    // The caller AFTER the reorder pass rewrote the call site to the new parameter order. The
    // `!` is LOAD-BEARING: `key` is `string?` and flows into the non-nullable `string value`
    // parameter, so stripping it introduces a real CS8604.
    private const string CallerReorderedSource
        = "#nullable enable\nclass Caller { void M(string? key) { Callee.Accept(key!, 1); } }";

    // The caller as loaded from disk, matching the pre-reorder callee signature.
    private const string CallerSource
        = "#nullable enable\nclass Caller { void M(string? key) { Callee.Accept(1, key!); } }";

    [Fact]
    public void Keeps_The_Load_Bearing_Forgiving_When_The_Stale_Workspace_Does_Not_Bind()
    {
        // The pre-#283-fix hazard, now made safe by the ERROR VETO alone: the published
        // workspace still carries the PRE-reorder callee, so the post-reorder call site does
        // not bind (CS1503) and the strip-diff must refuse to treat the missing CS8604 as
        // proof of redundancy.
        var output
            = RewriteUnderPublishedWorkspace(
                publishedCalleeSource: CalleeSource);

        Assert
            .Contains(
                "key!",
                output);
    }

    [Fact]
    public void Keeps_The_Load_Bearing_Forgiving_When_The_Workspace_Is_Folded_Post_Reorder()
    {
        // The ROOT-CAUSE fix path: the published workspace has the reorder rewrites folded in
        // (WorkspaceModel.WithRewrittenFiles), the call binds cleanly, and the strip-diff SEES
        // the CS8604 that stripping `key!` would introduce — the `!` survives on the merits.
        var output
            = RewriteUnderPublishedWorkspace(
                publishedCalleeSource: CalleeReorderedSource);

        Assert
            .Contains(
                "key!",
                output);
    }

    [Fact]
    public void Still_Strips_A_Genuinely_Redundant_Forgiving_Under_The_Folded_Workspace()
    {
        // No over-conservatism: with the post-reorder workspace folded in, the file binds
        // cleanly (the error veto stays quiet) and a `!` that IS redundant — the parameter is
        // `string?`, so stripping adds no warning — is still removed.
        var output
            = RewriteUnderPublishedWorkspace(
                callerSource: "#nullable enable\nclass Caller { void M(string? key) { Callee.Accept(key!, 1); } }",
                publishedCalleeSource: "#nullable enable\nclass Callee { public static void Accept(string? value, int n) { } }");

        Assert
            .Contains(
                "Callee.Accept(key, 1);",
                output);

        Assert
            .DoesNotContain(
                "key!",
                output);
    }

    // Publishes a one-project workspace whose compilation parses the given callee source (and
    // the pre-reorder caller), then — mirroring FormatRunner on a pre-pass-rewritten file —
    // parses the POST-reorder caller text fresh, binds it via ForSingleTree (the workspace swap
    // path), and runs the rewriter over it.
    private static string RewriteUnderPublishedWorkspace(
        string publishedCalleeSource,
        string callerSource = CallerReorderedSource)
    {
        var boundTree
            = CSharpSyntaxTree
                .ParseText(
                    callerSource,
                    path: CallerPath);

        try
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    WorkspaceWith(
                        publishedCalleeSource),
                    workspaceFingerprint: null);

            var semanticModel
                = SemanticModelProvider
                    .ForSingleTree(
                        boundTree);

            return new RedundantNullForgivingRewriter(
                semanticModel)
                .Visit(
                    boundTree.GetRoot())
                .ToFullString();
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);
        }
    }

    private static WorkspaceModel WorkspaceWith(
        string calleeSource)
    {
        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    NullableContextOptions.Enable,
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                CallerSource,
                                path: CallerPath),
                        CSharpSyntaxTree
                            .ParseText(
                                calleeSource,
                                path: CalleePath),
                    ]);

        TargetFramework targetFramework
            = new(
                "net9.0");

        ProjectCompilation projectCompilation
            = new(
                cSharpCompilation,
                new ProjectFile(
                    CompileFiles: [],
                    ConditionalDefineConstants: [],
                    DefineConstants: [],
                    ImplicitUsingsEnabled: false,
                    InternalsVisibleToAssemblies: [],
                    LangVersions: new Dictionary<TargetFramework, string>(),
                    NullableContextOptions: NullableContextOptions.Enable,
                    ProjectFilePath: "/repo/P.csproj",
                    ProjectReferences: [],
                    TargetFrameworks: [
                        targetFramework
                    ]),
                targetFramework);

        return new WorkspaceModel(
            Compilations: [
                projectCompilation
            ],
            FormattingScope: [],
            Universe: []);
    }
}
