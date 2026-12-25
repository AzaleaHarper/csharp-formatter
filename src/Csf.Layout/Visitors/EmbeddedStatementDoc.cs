using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc for the embedded body of a control-flow statement (<c>if</c>,
/// <c>else</c>, a loop, <c>using</c>, <c>lock</c>, <c>fixed</c>).
/// </summary>
/// <remarks>
/// <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> braces every bare body
/// (spec § 5) except one that straddles an <c>#if</c>/<c>#else</c>/<c>#endif</c>
/// directive, where the synthetic close brace would land in a disabled branch and
/// leave the file unbalanced under another symbol set (CS1513). That body alone is
/// rendered bare, indented one level under its header.
/// </remarks>
internal static class EmbeddedStatementDoc
{
    public static Doc Build(
        StatementSyntax body)
    {
        if (body is BlockSyntax block)
        {
            return BlockVisitor.BuildAfterHeader(block);
        }

        // BlockVisitor.Build emits the leading hard line for a braced body; a bare body
        // supplies its own so both shapes start on a fresh line.
        return new DocConcat(
            [
                HeaderComment(body),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(LineMode.Hard),
                            BlockVisitor.BuildEmbedded(body),
                        ])),
            ]);
    }

    /// <summary>
    /// The comment at the end of the header line above <paramref name="body"/>: it follows
    /// the header's last token, which the header's visitor wrote as text, and stays on that
    /// line (spec § 5).
    /// </summary>
    public static Doc HeaderComment(
        StatementSyntax body)
        => CommentVisitor.BuildSameLineTrailing(
            body
                .GetFirstToken()
                .GetPreviousToken());
}
