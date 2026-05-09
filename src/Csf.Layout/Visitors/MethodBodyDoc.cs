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
///   <item>Empty Allman block <c>{ }</c> on its own lines.</item>
/// </list>
/// </summary>
/// <remarks>
/// Non-empty bodies and expression bodies are explicitly out of scope until later phases
/// (Task 11 / <c>BlockVisitor</c>); each calling visitor rejects them up-front via
/// <see cref="RejectExpressionAndStatementBodies"/> so the failure surfaces at the
/// dispatch site rather than inside this helper.
/// </remarks>
internal static class MethodBodyDoc
{
    public static Doc Build(BaseMethodDeclarationSyntax member)
    {
        if (IsSemicolonTerminated(member))
        {
            return new DocText(";");
        }

        // Empty Allman block: `\n{\n}` at the member's current indent level.
        return new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);
    }

    public static void RejectExpressionAndStatementBodies(BaseMethodDeclarationSyntax member, string memberKind)
    {
        if (member.ExpressionBody is not null)
        {
            // Spec § 4.6: methods/ctors/operators/indexers are block-bodied only. The
            // Plan 3 rewriter will convert `=> expr;` to `{ return expr; }` syntactically.
            throw new NotImplementedException(
                $"{memberKind} may not have expression body per spec § 4.6 (rewriter is Plan 3)");
        }

        if (member.Body is { Statements.Count: > 0 })
        {
            throw new NotImplementedException("body content is Phase C scope");
        }
    }

    private static bool IsSemicolonTerminated(BaseMethodDeclarationSyntax member)
        => member.Body is null && member.SemicolonToken.IsKind(SyntaxKind.SemicolonToken);
}
