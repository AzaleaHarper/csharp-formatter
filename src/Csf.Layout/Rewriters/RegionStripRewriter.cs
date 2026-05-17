using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Removes <c>#region</c> and <c>#endregion</c> directive trivia. Spec § 4.12 row
/// "<c>#region</c> / <c>#endregion</c>" — markers are stripped; member order and
/// visibility are preserved (the <c>MemberReorderRewriter</c> handles ordering).
/// </summary>
public sealed class RegionStripRewriter
    : CSharpSyntaxRewriter
{
    public RegionStripRewriter()
        : base(
            visitIntoStructuredTrivia: true) { }

    public override SyntaxNode? VisitEndRegionDirectiveTrivia(
        EndRegionDirectiveTriviaSyntax node)
        => null;

    public override SyntaxNode? VisitRegionDirectiveTrivia(
        RegionDirectiveTriviaSyntax node)
        => null;
}
