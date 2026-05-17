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
///   <item>Empty body collapsed to <c>{ }</c> on the header line, or a populated
///     Allman block rendered through <see cref="BlockVisitor"/>.</item>
/// </list>
/// </summary>
/// <remarks>
/// Expression bodies (<c>=&gt; expr;</c>) currently flow through verbatim via
/// <see cref="ExpressionVisitor"/>; the spec's eventual rewrite to
/// <c>{ return expr; }</c> form is Plan 3 scope. Until then, expression bodies
/// render with <c>=&gt;</c> at line end and the expression on the next line at +1
/// indent — matching the lambda / switch-arm wrap shape from spec § 4.3.
/// </remarks>
internal static class MethodBodyDoc
{
    public static Doc Build(BaseMethodDeclarationSyntax member)
        => BuildBody(member.Body, member.ExpressionBody, member.SemicolonToken);

    /// <summary>
    /// Renders a function body from its raw parts, so non-<see cref="BaseMethodDeclarationSyntax"/>
    /// function-shaped nodes (notably <c>LocalFunctionStatementSyntax</c>) can share
    /// the same § 4.5 / § 4.6 body rules.
    /// </summary>
    public static Doc BuildBody(
        BlockSyntax? body, ArrowExpressionClauseSyntax? expressionBody, SyntaxToken semicolonToken)
    {
        if (expressionBody is { } arrow)
        {
            return BuildExpressionBody(arrow);
        }
        if (body is null && semicolonToken.IsKind(SyntaxKind.SemicolonToken))
        {
            return new DocText(";");
        }
        // Plan 4 Task 24e rule 1: an empty function body collapses to ` { }` on the
        // header line; a populated body keeps the Allman block shape.
        return BlockVisitor.BuildFunctionBody(body!);
    }

    public static void RejectExpressionBody(BaseMethodDeclarationSyntax member, string memberKind)
    {
        // No-op: expression bodies now render verbatim via Build. Kept as a stable
        // API surface for the call sites; Plan 3 may reintroduce a guarded throw
        // when the rewriter for `=> expr;` → `{ return expr; }` lands.
        _ = member;
        _ = memberKind;
    }

    private static DocConcat BuildExpressionBody(ArrowExpressionClauseSyntax expressionBody)
        // Shape: `\n        => expr;` — the `=>` lands at the start of the next line
        // at +1 above the method's own indent (i.e. the body level, matching where a
        // block-bodied method's statements would live). The DocLine has to live INSIDE
        // the DocIndent so the hard line picks up the +1 indent; otherwise it would
        // emit at the method-header's own level.
        // Plan 4 Task 24b rule 1: when the body is a binary expression it wraps below
        // `=>`; the binary's wrapping form supplies its own leading line break, so
        // `=>` carries no trailing space.
        => new DocConcat(
            [
                new DocIndent(1, new DocConcat(
                    [
                        new DocLine(LineMode.Hard),
                        new DocText(ArrowText(expressionBody.Expression)),
                        ExpressionVisitor.BuildBodyLevel(expressionBody.Expression),
                        new DocText(";"),
                    ])),
            ]);

    private static string ArrowText(ExpressionSyntax expression)
        => expression is BinaryExpressionSyntax ? "=>" : "=> ";
}
