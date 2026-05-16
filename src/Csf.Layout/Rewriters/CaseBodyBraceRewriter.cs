using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the statement list of every <see cref="SwitchSectionSyntax"/> in a
/// <see cref="BlockSyntax"/> so each case body is brace-delimited. Spec § 4.3
/// ("always wrap case body in { }"). A section that is already exactly one block
/// is left untouched. <see cref="Visitors.SwitchStatementVisitor"/> requires this
/// shape — without the rewrite it throws on bare 'case X: A(); break;' bodies.
/// </summary>
public sealed class CaseBodyBraceRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node)
    {
        node = (SwitchSectionSyntax)base.VisitSwitchSection(node)!;
        if (IsAlreadySingleBlock(node))
        {
            return node;
        }
        if (node.Statements.Count == 0)
        {
            return node; // shared-label group; the body lives on a later section
        }
        return node.WithStatements(
            SyntaxFactory.SingletonList<StatementSyntax>(
                SyntaxFactory.Block(node.Statements)));
    }

    private static bool IsAlreadySingleBlock(SwitchSectionSyntax section)
        => section.Statements is [BlockSyntax];
}
