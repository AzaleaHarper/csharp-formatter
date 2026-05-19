using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Loading;

/// <summary>One target framework's compilation across the whole universe.</summary>
public sealed record TfmCompilation(
    CSharpCompilation Compilation,
    TargetFramework TargetFramework);

/// <summary>
/// The loaded workspace the reorder consumes: one compilation per distinct target
/// framework, the formatting scope (the user's path arguments), and the file universe
/// (every <c>.cs</c> file in the enclosing solution).
/// </summary>
public sealed record WorkspaceModel(
    IReadOnlyList<TfmCompilation> Compilations,
    IReadOnlyList<string> FormattingScope,
    IReadOnlyList<string> Universe)
{
    /// <summary>
    /// Every <see cref="TfmCompilation"/> whose compilation has a syntax tree for
    /// <paramref name="filePath"/> — the set of target frameworks under which the
    /// file is parsed. The reorder unions a file's edits across this set.
    /// </summary>
    public IReadOnlyList<TfmCompilation> TfmCompilationsContaining(
        string filePath)
        => Compilations
            .Where(
                tfmCompilation =>
                tfmCompilation
                    .Compilation
                    .SyntaxTrees
                    .Any(syntaxTree => string.Equals(syntaxTree.FilePath, filePath, StringComparison.Ordinal)))
            .ToList();
}

/// <summary>
/// The outcome of <see cref="ProjectLoader.Load"/>. When <see cref="DisabledReason"/>
/// is non-null the loader could not produce a sound reference set, and the reorder must
/// be skipped for the whole run; <see cref="Model"/> is then <c>null</c>.
/// </summary>
public sealed record LoadResult(
    string? DisabledReason,
    WorkspaceModel? Model)
{
    /// <summary>True when a sound <see cref="Model"/> was produced.</summary>
    public bool ReorderEnabled
        => DisabledReason is null;

    public static LoadResult Disabled(
        string reason)
        => new(
            reason,
            Model: null);

    public static LoadResult Loaded(
        WorkspaceModel model)
        => new(
            DisabledReason: null,
            model);
}
