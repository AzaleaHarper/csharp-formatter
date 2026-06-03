using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The mark-and-sweep graph behind <see cref="CompilationUsageIndex"/>: nodes are
/// removal-candidate private methods, ANCHORS are methods referenced from live (non-candidate)
/// code, and an EDGE <c>encloser → referenced</c> records a reference made from inside another
/// candidate method. <see cref="LiveClosure"/> returns every method reachable from an anchor —
/// the live set; a candidate method absent from it is dead, INCLUDING a method referenced only
/// by other dead methods (its incoming edges all start at dead nodes).
/// </summary>
/// <remarks>
/// Built up by one walk over the compilation, then closed once. All symbols are stored as their
/// <c>OriginalDefinition</c> (the caller unwraps reduced/constructed forms first), compared with
/// <see cref="SymbolEqualityComparer.Default"/>.
/// </remarks>
internal sealed class ReachabilityGraph
{
    // Methods referenced from outside any removal-candidate method — the roots of the live closure.
    private readonly HashSet<IMethodSymbol> _anchors
        = new(
            SymbolEqualityComparer.Default);

    // method -> the candidate methods it references (its out-edges). A reference from non-candidate
    // code instead adds its target to _anchors.
    private readonly Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> _edges
        = new(
            SymbolEqualityComparer.Default);

    /// <summary>
    /// Every candidate method reachable from an anchor (a breadth-first closure over the edges).
    /// </summary>
    public HashSet<IMethodSymbol> LiveClosure()
    {
        HashSet<IMethodSymbol> live
            = new(
                _anchors,
                SymbolEqualityComparer.Default);

        Queue<IMethodSymbol> frontier
            = new(
                _anchors);

        while (frontier.Count > 0)
        {
            VisitNeighbours(
                frontier,
                live,
                frontier
                    .Dequeue());
        }

        return live;
    }

    private void VisitNeighbours(
        Queue<IMethodSymbol> frontier,
        HashSet<IMethodSymbol> live,
        IMethodSymbol method)
    {
        if (!_edges
            .TryGetValue(
                method,
                out var targets))
        {
            return;
        }

        foreach (var target in targets)
        {
            EnqueueIfNewlyLive(
                frontier,
                live,
                target);
        }
    }

    private static void EnqueueIfNewlyLive(
        Queue<IMethodSymbol> frontier,
        HashSet<IMethodSymbol> live,
        IMethodSymbol target)
    {
        if (!live
            .Add(
                target))
        {
            return;
        }

        frontier
            .Enqueue(
                target);
    }

    /// <summary>
    /// Records a reference to <paramref name="referenced"/>. When
    /// <paramref name="enclosingCandidate"/> is null the reference came from live code, so
    /// <paramref name="referenced"/> is anchored; otherwise it is an out-edge of the encloser.
    /// </summary>
    public void Record(
        IMethodSymbol? enclosingCandidate,
        IMethodSymbol referenced)
    {
        if (enclosingCandidate is null)
        {
            _anchors
                .Add(
                    referenced);

            return;
        }

        EdgesOf(
            enclosingCandidate)
            .Add(
                referenced);
    }

    private HashSet<IMethodSymbol> EdgesOf(
        IMethodSymbol method)
    {
        if (!_edges
            .TryGetValue(
                method,
                out var targets))
        {
            targets
                = new HashSet<IMethodSymbol>(
                    SymbolEqualityComparer.Default);

            _edges
                .Add(
                    method,
                    targets);
        }

        return targets;
    }
}
