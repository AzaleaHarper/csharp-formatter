using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// A rewriter that can be run again with care: <see cref="LeavingWhatWouldLoseAComment"/>
/// rewrites as it does, except that a node whose rewrite would drop or copy a comment stays
/// as it is written.
/// </summary>
/// <remarks>
/// A rewrite that builds new nodes knows the comments it was written for; one anywhere else
/// (<c>new /* why */ Order()</c>) would be lost with the token it stands on. Leaving that one
/// place alone keeps the comment and the rest of the file's rewrites. The care costs a count
/// of the comments at every node, so <see cref="RewriterPipeline"/> and the semantic pipeline
/// pay for it only when a plain run has lost one.
/// </remarks>
public abstract class CommentKeepingRewriter
    : CSharpSyntaxRewriter
{
    private bool _leavesWhatWouldLoseAComment;

    /// <summary>
    /// A copy of this rewriter that leaves such nodes alone; this one, which other threads may
    /// share, stays as it is.
    /// </summary>
    internal CommentKeepingRewriter LeavingWhatWouldLoseAComment()
    {
        var copy
            = (CommentKeepingRewriter)MemberwiseClone();

        copy._leavesWhatWouldLoseAComment
            = true;

        return copy;
    }

    [return: NotNullIfNotNull(nameof(node))]
    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        var rewritten
            = base.Visit(node);

        return !_leavesWhatWouldLoseAComment
            || node is null
            || CommentConservation.Holds(
                node,
                rewritten)
            ? rewritten
            : node;
    }
}
