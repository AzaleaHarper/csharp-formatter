using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the using-BLOCK form (<see cref="UsingStatementSyntax"/>) —
/// <c>using (resource) { body }</c> and <c>await using (resource) { body }</c>.
/// Spec § 4.5 (Allman braces; bare-body <c>using (x) DoIt();</c> throws — Plan 3
/// rewriter scope).
/// </summary>
/// <remarks>
/// The using-DECLARATION form (<c>using var x = GetIt();</c>) is a
/// <see cref="LocalDeclarationStatementSyntax"/> with the using keyword on the
/// declaration, NOT a <see cref="UsingStatementSyntax"/>; it is already handled by
/// <see cref="LocalDeclarationVisitor"/> via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>.
/// This visitor only handles the parenthesized statement form.
/// </remarks>
internal static class UsingStatementVisitor
{
    public static Doc Build(UsingStatementSyntax @using)
        => new DocConcat([new DocText(BuildHeader(@using)), BuildBracedBody(@using.Statement)]);

    private static Doc BuildBracedBody(StatementSyntax body)
    {
        if (body is not BlockSyntax block)
        {
            throw new NotImplementedException(
                "bare-body using (e.g. `using (x) DoIt();`) requires a syntax rewrite "
                + "to add braces per spec § 4.5; the rewriter is Plan 3 rewriter scope");
        }
        return BlockVisitor.Build(block);
    }

    private static string BuildHeader(UsingStatementSyntax @using)
    {
        // Render the entire using-statement WITHOUT its body, then strip everything
        // from the first `{` onward — same trick LoopStatementVisitor uses for
        // for/foreach headers. This keeps spacing inside `(var x = expr)` canonical
        // and naturally handles both Declaration and Expression forms without us
        // branching on which one is set.
        var blockSyntax = SyntaxFactory.Block();
        var fullText = @using.WithStatement(blockSyntax).WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        var braceIndex = fullText.IndexOf('{');
        return fullText[..braceIndex].TrimEnd();
    }
}
