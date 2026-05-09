using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared body renderer for the "function-shaped" members that all share the same
/// body rules per spec § 4.5 / § 4.6: methods, constructors, destructors, operators,
/// and conversion operators. Each is either:
/// <list type="bullet">
///   <item>Body-less with a trailing semicolon (abstract / partial / extern / interface
///     declaration) — emits <c>;</c>.</item>
///   <item>Empty Allman block <c>{ }</c> on its own lines, or a populated block
///     rendered through <see cref="BlockVisitor"/>.</item>
/// </list>
/// </summary>
/// <remarks>
/// Expression bodies (<c>=&gt; expr;</c>) remain explicitly out of scope per spec § 4.6
/// — Plan 3's rewriter converts them to <c>{ return expr; }</c> syntactically. Each
/// calling visitor still rejects them up-front via <see cref="RejectExpressionBody"/>
/// so the failure surfaces at the dispatch site.
/// </remarks>
internal static class MethodBodyDoc
{
    public static Doc Build(BaseMethodDeclarationSyntax member)
    {
        if (IsSemicolonTerminated(member))
        {
            return new DocText(";");
        }
        return BlockVisitor.Build(member.Body!);
    }

    public static void RejectExpressionBody(BaseMethodDeclarationSyntax member, string memberKind)
    {
        if (member.ExpressionBody is not null)
        {
            // Spec § 4.6: methods/ctors/operators/indexers are block-bodied only. The
            // Plan 3 rewriter will convert `=> expr;` to `{ return expr; }`.
            throw new NotImplementedException(
                $"{memberKind} may not have expression body per spec § 4.6 (rewriter is Plan 3)");
        }
    }

    private static bool IsSemicolonTerminated(BaseMethodDeclarationSyntax member)
        => member.Body is null && member.SemicolonToken.IsKind(SyntaxKind.SemicolonToken);
}
