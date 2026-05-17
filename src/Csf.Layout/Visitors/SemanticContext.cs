using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// An ambient holder for the <see cref="SemanticModel"/> of the tree currently being
/// rendered. The layout visitors are all <c>static</c> and threading a model through
/// every <c>Build</c> signature would touch the whole visitor surface; instead
/// <see cref="CSharpDocBuilder.Build(Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax, SemanticModel?)"/>
/// opens a scope for the duration of one render and the chain-chop layer reads it.
/// </summary>
/// <remarks>
/// The model — when present — is bound to the <em>rewritten</em> tree the renderer
/// walks, so <see cref="SemanticModel.GetSymbolInfo(SyntaxNode, System.Threading.CancellationToken)"/>
/// lookups on chain receivers resolve. When no model is available (file-only mode, or a
/// direct visitor unit test) <see cref="Current"/> is null and the chain-chop layer
/// falls back to the identifier-casing heuristic.
/// <para>
/// The slot is <see cref="System.Threading.AsyncLocal{T}"/>-backed so the CLI's parallel
/// per-file formatting loop keeps each file's model isolated to its own async flow.
/// </para>
/// </remarks>
internal static class SemanticContext
{
    private static readonly AsyncLocal<SemanticModel?> Slot = new();

    /// <summary>The model for the tree currently being rendered, or null.</summary>
    public static SemanticModel? Current
        => Slot
            .Value;

    /// <summary>
    /// Opens a render scope binding <paramref name="model"/> as the ambient model.
    /// Disposing the returned scope restores the previous value, so nested renders and
    /// the no-model case both behave.
    /// </summary>
    public static Scope Enter(
        SemanticModel? model)
        => new(
            model);

    internal readonly struct Scope
        : IDisposable
    {
        private readonly SemanticModel? _previous;

        public Scope(
            SemanticModel? model)
        {
            _previous
                = Slot
                    .Value;

            Slot
                .Value = model;
        }

        public void Dispose()
            => Slot.Value = _previous;
    }
}
