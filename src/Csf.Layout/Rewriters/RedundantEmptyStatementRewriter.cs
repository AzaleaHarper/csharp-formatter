using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Removes a redundant empty statement — a stray <c>;</c> that is a no-op in a
/// statement list, e.g. <c>{ DoThing(); ; MoreThing(); }</c> becomes
/// <c>{ DoThing(); MoreThing(); }</c>. The lone semicolon contributes nothing.
/// <para>
/// SAFETY: the statement is dropped ONLY when its parent is a <see cref="BlockSyntax"/>
/// (a free-standing entry in a statement list). That excludes the cases where the
/// semicolon is load-bearing:
/// <list type="bullet">
/// <item>an empty statement used as an embedded body — <c>while (Probe()) ;</c>,
/// <c>for (;;) ;</c>, <c>if (x) ;</c> — where the <c>;</c> IS the loop/if body (its
/// parent is the loop/if node, not a block); removing it is a syntax error.</item>
/// <item>a labeled empty statement — <c>end: ;</c> (parent is a
/// <c>LabeledStatementSyntax</c>) — where the label needs a following statement.</item>
/// </list>
/// A semicolon carrying comment trivia (leading or trailing) is also kept, so no
/// comment is ever lost.
/// </para>
/// </summary>
public sealed class RedundantEmptyStatementRewriter
    : CSharpSyntaxRewriter
{
    private static bool HasComment(
        SyntaxTriviaList triviaList)
        => triviaList
            .Any(
                IsComment);

    private static bool IsComment(
        SyntaxTrivia syntaxTrivia)
        => syntaxTrivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || syntaxTrivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia);

    /// <summary>
    /// True when the empty statement is a free-standing entry in a block and carries no
    /// comment trivia — the only shape from which it can be dropped without changing
    /// syntax or losing a comment.
    /// </summary>
    private static bool IsRemovable(
        EmptyStatementSyntax node)
        => node.Parent is BlockSyntax
            && !HasComment(
                node
                    .GetLeadingTrivia())
            && !HasComment(
                node
                    .GetTrailingTrivia());

    public override SyntaxNode? VisitEmptyStatement(
        EmptyStatementSyntax node)
    {
        if (IsRemovable(node))
        {
            return null;
        }

        return node;
    }
}
