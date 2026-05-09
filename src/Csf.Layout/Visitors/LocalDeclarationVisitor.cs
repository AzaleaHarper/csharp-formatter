using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a local variable declaration statement: <c>var x = expr;</c>,
/// <c>int x = 0;</c>, <c>const int X = 1;</c>, <c>int a, b;</c>. Spec § 4.9 (spaces);
/// the visitor preserves the author's <c>var</c>/explicit-type choice as written.
/// </summary>
/// <remarks>
/// Plan 2 leaf rendering — the entire declaration text comes from
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>. The expression on the right
/// of <c>=</c> is preserved as the parser saw it; Plan 3 / Plan 4 add expression-level
/// layout (Task 17 onward) and the <c>var</c>↔explicit rewriter.
/// </remarks>
internal static class LocalDeclarationVisitor
{
    public static Doc Build(LocalDeclarationStatementSyntax local)
    {
        // NormalizeWhitespace canonicalizes spacing inside the declaration (e.g.
        // `int x=1` → `int x = 1`); the SemicolonToken is part of the syntax and is
        // included in the rendered text. Trim drops the leading/trailing whitespace
        // NormalizeWhitespace adds.
        var declarationText = local.NormalizeWhitespace().ToFullString().Trim();
        return new DocText(declarationText);
    }
}
