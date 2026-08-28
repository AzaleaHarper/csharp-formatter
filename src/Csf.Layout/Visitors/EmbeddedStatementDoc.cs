using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc for the embedded body of a control-flow statement
/// (<c>if</c>/<c>else</c>, a loop, <c>using</c>, <c>lock</c>/<c>fixed</c>). Spec § 4.5
/// requires Allman braces, so <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/>
/// normally braces every bare body upstream and the body arrives as a
/// <see cref="BlockSyntax"/>.
/// <para>
/// A bare (non-block) body survives the rewriter ONLY when it straddles a conditional
/// <c>#if</c>/<c>#else</c>/<c>#endif</c> directive: bracing it there would drop the
/// synthetic close-brace into a disabled branch and unbalance the build under a
/// different symbol configuration (Serilog <c>JsonValueFormatter</c>, CS1513). Such a
/// body is rendered bare — indented one level under its header, with the directive
/// trivia preserved — which round-trips and compiles in every configuration.
/// </para>
/// </summary>
internal static class EmbeddedStatementDoc
{
    public static Doc Build(
        StatementSyntax body)
    {
        if (body is BlockSyntax block)
        {
            return BlockVisitor
                .Build(
                    block);
        }

        // Allman would put braces here; this bare body cannot take them. Mirror the
        // braced shape's leading hard line (BlockVisitor.Build emits one) and indent
        // the statement a level under the header.
        return new DocIndent(
            1,
            new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    BlockVisitor
                        .BuildEmbedded(
                            body),
                ]));
    }
}
