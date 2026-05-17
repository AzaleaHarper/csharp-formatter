using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the control-transfer "jump" statements (spec § 4.8 — these
/// statements are surrounded by blank lines inside a block by
/// <see cref="BlockVisitor"/>). One visitor handles all five kinds:
/// <list type="bullet">
///   <item><see cref="ReturnStatementSyntax"/> — <c>return;</c> / <c>return expr;</c>.</item>
///   <item><see cref="BreakStatementSyntax"/> — <c>break;</c>.</item>
///   <item><see cref="ContinueStatementSyntax"/> — <c>continue;</c>.</item>
///   <item><see cref="ThrowStatementSyntax"/> — <c>throw;</c> / <c>throw expr;</c>.</item>
///   <item><see cref="YieldStatementSyntax"/> — <c>yield return expr;</c> / <c>yield break;</c>.</item>
/// </list>
/// </summary>
/// <remarks>
/// Plan 2 leaf rendering: keyword tokens come from <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>
/// of the surrounding statement and the trailing semicolon, with the embedded expression
/// (if any) rendered by <see cref="ExpressionVisitor"/> so kind-specific layout fires
/// — chiefly the ternary chop (spec § 4.3) on <c>return cond ? a : b;</c>. The other
/// four jump kinds keep the simple full-text path until they need it. Surrounding
/// blank lines are NOT added by this visitor — that is <see cref="BlockVisitor"/>'s
/// responsibility (it sees the boundary between adjacent statements).
/// </remarks>
internal static class JumpStatementVisitor
{
    public static Doc Build(StatementSyntax statement)
    {
        RejectUnsupported(statement);
        if (statement is ReturnStatementSyntax { Expression: not null } @return)
        {
            return BuildReturnWithExpression(@return);
        }
        return new DocText(statement.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim());
    }

    /// <summary>
    /// True for the five jump statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/> to decide where to insert spec § 4.8 blank lines.
    /// </summary>
    public static bool IsJumpStatement(StatementSyntax statement)
        => statement is BreakStatementSyntax
            or ContinueStatementSyntax
            or ReturnStatementSyntax
            or ThrowStatementSyntax
            or YieldStatementSyntax;

    private static DocConcat BuildReturnWithExpression(ReturnStatementSyntax @return)
    {
        // Plan 4 Task 24b rule 4: a `return` of a binary expression puts `return` alone
        // on its line; the binary's wrapping form supplies its own leading line break,
        // so the expression renders below `return`. Every other expression keeps the
        // inline `return <expr>;` form.
        var expression = @return.Expression!;
        if (expression is BinaryExpressionSyntax)
        {
            return new DocConcat(
                [
                    new DocText("return"),
                    ExpressionVisitor.BuildBodyLevel(expression),
                    new DocText(";"),
                ]);
        }
        return new DocConcat(
            [
                new DocText("return "),
                ExpressionVisitor.Build(expression),
                new DocText(";"),
            ]);
    }

    private static void RejectUnsupported(StatementSyntax statement)
    {
        if (!IsJumpStatement(statement))
        {
            throw new ArgumentException(
                $"JumpStatementVisitor does not handle {statement.GetType().Name}",
                nameof(statement));
        }
    }
}
