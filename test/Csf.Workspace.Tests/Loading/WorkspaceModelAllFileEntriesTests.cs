using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Finding 1 (#151 § 6): <see cref="WorkspaceModel.AllFileEntries"/> — and therefore the
/// <see cref="WorkspaceFingerprint"/> the on-disk cache key folds in — must distinguish two
/// workspace environments that parse the SAME file bytes but under a different TFM/fidelity
/// environment. The nullable-sensitive removal rule's output differs across them (the host-fallback
/// floor keeps a <c>!</c> the accurate environment strips — spec § 6), so they must NOT hash to the
/// same fingerprint, else the cache could serve one environment's stale output for the other. The
/// per-project SHAPE entries (TFM moniker + <see cref="ProjectCompilation.ReferencesAreApproximate"/>)
/// are what carry that discrimination; the deduped file entries alone are byte-identical across the
/// two environments.
/// </summary>
public sealed class WorkspaceModelAllFileEntriesTests
{
    private const string FilePath
        = "/repo/C.cs";

    private const string Source
        = "class C { }";

    [Fact]
    public void Fingerprint_Differs_Between_A_Single_Tfm_Net9_And_A_Multi_Tfm_Host_Fallback_Environment()
    {
        // Single-TFM net9 (accurate): the file parses under exactly one accurate compilation.
        var singleTfmNet9
            = WorkspaceFingerprint
                .Compute(
                    SingleTfmNet9Workspace()
                        .AllFileEntries());

        // Multi-TFM (net9 + a netstandard2.0 host-fallback): the SAME file bytes, but a second TFM
        // compilation whose references are APPROXIMATE — the floor environment. The shape entries
        // differ (an extra (project, netstandard2.0)=approximate entry), so the fingerprint differs.
        var multiTfmHostFallback
            = WorkspaceFingerprint
                .Compute(
                    MultiTfmHostFallbackWorkspace()
                        .AllFileEntries());

        Assert
            .NotEqual(
                singleTfmNet9,
                multiTfmHostFallback);
    }

    private static WorkspaceModel SingleTfmNet9Workspace()
        => new(
            Compilations: [
                CompilationFor(
                    "net9.0",
                    referencesAreApproximate: false),
            ],
            FormattingScope: [],
            Universe: []);

    private static WorkspaceModel MultiTfmHostFallbackWorkspace()
        => MultiTfmWorkspace(netstandardReferencesAreApproximate: true);

    [Fact]
    public void Fingerprint_Differs_When_Only_A_Tfms_Reference_Fidelity_Changes()
    {
        // Two environments with the SAME projects, TFMs, and file bytes — differing ONLY in whether
        // the netstandard2.0 TFM resolved to accurate or APPROXIMATE references. The floor engages in
        // exactly one, so the removal rule's output differs; the fingerprints must too. This isolates
        // the fidelity flag as a fingerprint input (the TFM set is held constant here).
        var accurate
            = WorkspaceFingerprint
                .Compute(
                    MultiTfmWorkspace(
                        netstandardReferencesAreApproximate: false)
                        .AllFileEntries());

        var approximate
            = WorkspaceFingerprint
                .Compute(
                    MultiTfmWorkspace(
                        netstandardReferencesAreApproximate: true)
                        .AllFileEntries());

        Assert
            .NotEqual(
                accurate,
                approximate);
    }

    private static WorkspaceModel MultiTfmWorkspace(
        bool netstandardReferencesAreApproximate)
        => new(
            Compilations: [
                CompilationFor(
                    "net9.0",
                    referencesAreApproximate: false),
                CompilationFor(
                    "netstandard2.0",
                    netstandardReferencesAreApproximate),
            ],
            FormattingScope: [],
            Universe: []);

    // One (project, TFM) compilation parsing the shared FilePath under the given moniker + fidelity.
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
                                    Source,
                                    path: FilePath)
                        ]),
                "/repo/P.csproj",
                new TargetFramework(
                    moniker),
                referencesAreApproximate);
}
