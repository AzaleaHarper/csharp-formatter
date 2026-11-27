using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>
/// One target framework's compilation of ONE project. Each (project, TFM) pair gets
/// its own compilation so global usings, conditional defines, and namespace imports
/// do not cross project boundaries — matching the compilation model MSBuild builds.
/// </summary>
/// <remarks>
/// Replaces the previous one-compilation-per-TFM model, which lumped every project's
/// syntax trees into a shared <see cref="CSharpCompilation"/> per TFM. That model let
/// a <c>global using</c> alias declared in one project shadow type lookups in every
/// other project at the same TFM — a silent correctness bug that manifested as
/// <c>CS1503</c>s after the parameter-reorder pass rewrote a derived class's
/// constructor declaration while leaving its (apparently base-class-targeted) call
/// sites alone.
/// </remarks>
public sealed record ProjectCompilation(
    CSharpCompilation Compilation,
    ProjectFile Project,
    TargetFramework TargetFramework)
{
    // file path -> the syntax tree of that file in this compilation. Built lazily on
    // first lookup; the compilation is immutable so the index never invalidates.
    // LazyInitializer.EnsureInitialized publishes the built dictionary atomically so
    // parallel reorder passes can call SyntaxTreeFor concurrently.
    private Dictionary<string, SyntaxTree>? _treesByPath;

    /// <summary>
    /// Whether this TFM's BCL reference assemblies are an APPROXIMATE host-runtime fallback
    /// (net11's fully-annotated TPA) rather than the TFM's real annotated reference facade —
    /// set at build time exactly when <see cref="FrameworkReferences.RefAssemblies(TargetFramework, out bool)"/>
    /// fell back to the host TPA (a <c>netstandard*</c>/<c>net4x</c> moniker, or a
    /// <c>net{N}.{M}</c> whose ref pack is not installed).
    /// </summary>
    /// <remarks>
    /// When <c>true</c> csf CANNOT accurately model this TFM's nullable annotations — its
    /// "netstandard2.0" compilation carries net11's annotations, a lie. The nullable-sensitive
    /// removal rules (<c>RedundantNullForgiving</c> now; <c>RedundantCast</c> later) therefore
    /// must NOT strip on the strength of a redundancy they cannot prove under the real facade
    /// (the multi-TFM removal-safety floor, spec § 6; see
    /// <see cref="Csf.Workspace.SemanticModelProvider.ProjectHasApproximateTfmReferences"/>).
    /// A false-negative (a kept-but-redundant suppression) is safe; a false-positive (a
    /// wrongly-stripped load-bearing suppression) is a net-new build break. Defaults to
    /// <c>false</c> (accurate) so test fixtures and the single-file path stay byte-identical.
    /// The nullable-INDEPENDENT rules (<c>UnusedUsing</c>, <c>UnusedPrivateMember</c>) do NOT
    /// gate on this — their verdicts are host-fallback-safe.
    /// </remarks>
    public bool ReferencesAreApproximate { get; init; }

    /// <summary>
    /// The syntax tree in this compilation whose <see cref="SyntaxTree.FilePath"/> is
    /// <paramref name="filePath"/>, or <c>null</c> when no such tree exists.
    /// </summary>
    /// <remarks>
    /// Replaces a linear scan over <see cref="Compilation.SyntaxTrees"/>: the per-file
    /// rewrite pass invokes this once per (file, project, TFM) tuple, which is
    /// O(universe × compilations) without an index.
    /// </remarks>
    public SyntaxTree? SyntaxTreeFor(
        string filePath)
    {
        var treesByPath
            = LazyInitializer
                .EnsureInitialized(
                    ref _treesByPath,
                    () => BuildTreesByPath(Compilation));

        return treesByPath
            .TryGetValue(
                filePath,
                out var syntaxTree)
            ? syntaxTree
            : null;
    }

    private static Dictionary<string, SyntaxTree> BuildTreesByPath(
        CSharpCompilation compilation)
    {
        Dictionary<string, SyntaxTree> treesByPath
            = new(
                StringComparer.Ordinal);

        // First-match-wins matches the previous semantics — within a single
        // compilation each file is added once during loader parsing.
        foreach (SyntaxTree syntaxTree in compilation
                .SyntaxTrees)
        {
            treesByPath
                .TryAdd(
                    syntaxTree.FilePath,
                    syntaxTree);
        }

        return treesByPath;
    }
}
