using System.Collections.Concurrent;
using Csf.Domain;
using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Memoises the layout of each lambda body within one document build.
/// </summary>
/// <remarks>
/// A lambda in argument position is assembled in several forms (inline, wrapped, the
/// argument list's own inline form), and laying the body out again for each form makes a
/// nest of lambdas cost 2^depth body layouts. The layout is a pure function of the node
/// within a build, so one instance is shared by every form.
/// </remarks>
internal sealed class LambdaBodyDocs
{
    private int _builds;

    private readonly ConcurrentDictionary<SyntaxNode, Doc> _docs
        = new(
            ReferenceEqualityComparer.Instance);

    /// <summary>Gets the number of bodies laid out rather than served from the memo.</summary>
    public int Builds
        => _builds;

    /// <summary>Gets the layout of <paramref name="body"/>, building it on first use.</summary>
    public Doc GetOrBuild(
        SyntaxNode body,
        Func<SyntaxNode, Doc> build)
        => _docs
            .GetOrAdd(
                body,
                node =>
                    {
                        Interlocked
                            .Increment(
                                ref _builds);

                        return build(
                            node);
                    });
}
