using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="TryStatementSyntax"/>. Spec § 4.5 (Allman everywhere
/// — each <c>try</c>/<c>catch</c>/<c>finally</c> keyword on its own line, body in
/// braces; same shape as <c>else</c>/<c>else if</c> in
/// <see cref="IfStatementVisitor"/>).
/// </summary>
/// <remarks>
/// A <see cref="CatchClauseSyntax"/> always carries a <see cref="BlockSyntax"/> body
/// (language-enforced), so there is no bare-body catch case to throw on. The optional
/// <see cref="CatchClauseSyntax.Declaration"/> and <see cref="CatchClauseSyntax.Filter"/>
/// (the <c>when (expr)</c> clause) are rendered piecewise — see
/// <see cref="BuildCatchHeader"/> for why we cannot just NormalizeWhitespace the
/// whole catch clause.
/// </remarks>
internal static class TryStatementVisitor
{
    public static Doc Build(TryStatementSyntax @try)
    {
        var docList = new List<Doc>(2 + @try.Catches.Count + 1)
        {
            new DocText("try"),
            BlockVisitor.Build(@try.Block),
        };
        AppendCatches(docList, @try.Catches);
        AppendFinally(docList, @try.Finally);
        return new DocConcat(docList);
    }

    private static void AppendCatches(List<Doc> docList, SyntaxList<CatchClauseSyntax> catches)
    {
        foreach (var @catch in catches)
        {
            docList.Add(BuildCatch(@catch));
        }
    }

    private static void AppendDeclaration(List<string> pieces, CatchDeclarationSyntax? declaration)
    {
        if (declaration is null)
        {
            return;
        }
        pieces.Add(declaration.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());
    }

    private static void AppendFilter(List<string> pieces, CatchFilterClauseSyntax? filter)
    {
        if (filter is null)
        {
            return;
        }
        pieces.Add(filter.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());
    }

    private static void AppendFinally(List<Doc> docList, FinallyClauseSyntax? @finally)
    {
        if (@finally is null)
        {
            return;
        }
        docList.Add(BuildFinally(@finally));
    }

    private static DocConcat BuildCatch(CatchClauseSyntax @catch)
        // Spec § 4.5 Allman: `catch` keyword (with optional declaration + filter) on its
        // own line above the body brace.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText(BuildCatchHeader(@catch)),
                BlockVisitor.Build(@catch.Block),
            ]);

    private static string BuildCatchHeader(CatchClauseSyntax @catch)
    {
        // Roslyn's NormalizeWhitespace drops the space between the `(...)` declaration
        // and the `when` keyword (e.g. produces `catch (T ex)when (expr)`), so we
        // render each header piece separately and join with single spaces. Each piece
        // gets its own NormalizeWhitespace pass, which canonicalizes spacing INSIDE
        // the piece without touching the boundaries between pieces.
        var pieces = new List<string> { "catch" };
        AppendDeclaration(pieces, @catch.Declaration);
        AppendFilter(pieces, @catch.Filter);
        return string.Join(" ", pieces);
    }

    private static DocConcat BuildFinally(FinallyClauseSyntax @finally)
        // Spec § 4.5 Allman: `finally` keyword on its own line above the body brace.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("finally"),
                BlockVisitor.Build(@finally.Block),
            ]);
}
