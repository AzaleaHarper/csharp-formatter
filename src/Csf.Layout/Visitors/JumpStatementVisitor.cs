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
    // The `return ` keyword always renders inline before the returned expression.
    private const string ReturnKeyword
        = "return ";

    // The `throw ` keyword always renders inline before the thrown expression.
    private const string ThrowKeyword
        = "throw ";

    public static Doc Build(
        StatementSyntax statement)
    {
        RejectUnsupported(
            statement);

        if (statement is ReturnStatementSyntax
            {
                Expression: not null
            } @return)
        {
            return BuildReturnWithExpression(
                @return);
        }

        if (statement is ThrowStatementSyntax
            {
                Expression: not null
            } @throw)
        {
            return BuildThrowWithExpression(
                @throw);
        }

        DocText statementText
            = new(
                statement
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim());

        // `yield return expr;` stays on one line while the line fits, and otherwise breaks
        // as `return expr;` does (wrap to 80).
        return statement is YieldStatementSyntax
        {
            Expression: { } yielded
        }
            ? FlatWhileItFits
                .Build(
                    statement,
                    statementText,
                    () =>
                        new DocConcat(
                            [
                                new DocText(
                                    "yield return "),
                                ExpressionVisitor
                                    .BuildBodyLevelInline(
                                        yielded),
                                new DocText(
                                    ";")
                            ]))
            : statementText;
    }

    private static void RejectUnsupported(
        StatementSyntax statement)
    {
        if (!IsJumpStatement(
            statement))
        {
            throw new ArgumentException(
                $"JumpStatementVisitor does not handle {statement
                    .GetType()
                    .Name}",
                nameof(statement));
        }
    }

    private static DocConcat BuildReturnWithExpression(
        ReturnStatementSyntax @return)
    {
        // Plan 4 Task 24f gap 1: a `return` of a binary expression keeps the first
        // operand on the `return` line; only the 2nd-and-later operators wrap below.
        // Every other expression keeps the inline `return <expr>;` form.
        var expressionSyntax
            = @return
                .Expression!;

        return new DocConcat(
            [
                CommentVisitor
                    .OperatorThen(
                        ReturnKeyword.TrimEnd(),
                        @return.ReturnKeyword,
                        expressionSyntax,
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                expressionSyntax)),
                new DocText(
                    ";"),
            ]);
    }

    private static DocConcat BuildThrowWithExpression(
        ThrowStatementSyntax @throw)
    {
        // Plan 4 Task 24g gap 1: the thrown expression routes through the dispatcher
        // so an object creation (`throw new X(args)`) chops its argument list and a
        // binary expression keeps its first operand on the `throw` line.
        var expressionSyntax
            = @throw
                .Expression!;

        return new DocConcat(
            [
                CommentVisitor
                    .OperatorThen(
                        ThrowKeyword.TrimEnd(),
                        @throw.ThrowKeyword,
                        expressionSyntax,
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                expressionSyntax)),
                new DocText(
                    ";"),
            ]);
    }

    /// <summary>
    /// True for the five jump statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/> to decide where to insert spec § 4.8 blank lines.
    /// </summary>
    public static bool IsJumpStatement(
        StatementSyntax statement)
        => statement is BreakStatementSyntax
            or ContinueStatementSyntax
            or ReturnStatementSyntax
            or ThrowStatementSyntax
            or YieldStatementSyntax;
}
