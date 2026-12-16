using System.Collections.Concurrent;
using Csf.Domain;
using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// One layout per lambda body within one document build. A lambda in argument position is
/// assembled in more than one form (its inline form, its wrapped form, the argument list's
/// own inline form), and each form used to lay the body out again. A body that holds such a
/// lambda doubled the work per level, so a nest d deep cost 2^d body layouts: depth 12 took
/// 22 s for one small file, depth 14 over two minutes. The body's layout is a pure function
/// of its node within a build, so it is built once and shared by every form; the renderer
/// prints one form, so the shared instance is printed once.
/// </summary>
internal sealed class LambdaBodyDocs
{
    private int _builds;

    private readonly ConcurrentDictionary<SyntaxNode, Doc> _docs
        = new(
            ReferenceEqualityComparer.Instance);

    /// <summary>How many bodies were laid out, as against served from the memo: one per lambda body.</summary>
    public int Builds
        => _builds;

    /// <summary>The layout of <paramref name="body"/>, built by <paramref name="build"/> on first use.</summary>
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
