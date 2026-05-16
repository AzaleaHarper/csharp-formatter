using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the embedded statement of a <see cref="UsingStatementSyntax"/> in a
/// <see cref="BlockSyntax"/> when it is not already a block. Spec § 4.5 ("using:
/// braces required, even single-statement bodies"). A chained 'using (a) using (b)
/// { ... }' keeps its inner using as the body — only a non-block, non-using body
/// is wrapped.
/// </summary>
public sealed class BareUsingBraceRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitUsingStatement(UsingStatementSyntax node)
    {
        node = (UsingStatementSyntax)base.VisitUsingStatement(node)!;
        if (node.Statement is BlockSyntax or UsingStatementSyntax)
        {
            return node;
        }
        return node.WithStatement(
            SyntaxFactory.Block(SyntaxFactory.SingletonList(node.Statement)));
    }
}
