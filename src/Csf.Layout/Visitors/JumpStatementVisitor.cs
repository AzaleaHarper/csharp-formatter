using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the jump statements: <c>return</c>, <c>break</c>, <c>continue</c>,
/// <c>throw</c> and <c>yield</c>.
/// </summary>
/// <remarks>
/// The blank lines around a jump statement (spec § 8) are emitted by
/// <see cref="BlockVisitor"/>, which sees the boundary between adjacent statements.
/// </remarks>
internal static class JumpStatementVisitor
{
    private const string ReturnKeyword
        = "return ";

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
                NormalizedText
                    .FlatText(
                        statement));

        // `yield return value` lays its value out as `return` does (spec § 3).
        return statement is YieldStatementSyntax
        {
            Expression: { } yielded
        } @yield
            ? new DocConcat(
                [
                    CommentVisitor
                        .OperatorThen(
                            "yield return",
                            @yield
                                .ReturnOrBreakKeyword,
                            yielded,
                            ExpressionVisitor
                                .Build(
                                    yielded)),
                    new DocText(
                        ";")
                ])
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
        var expressionSyntax
            = @return
                .Expression!;

        return new DocConcat(
            [
                CommentVisitor
                    .OperatorThen(
                        ReturnKeyword
                            .TrimEnd(),
                        @return
                            .ReturnKeyword,
                        expressionSyntax,
                        ExpressionVisitor
                            .Build(
                                expressionSyntax)),
                new DocText(
                    ";"),
            ]);
    }

    private static DocConcat BuildThrowWithExpression(
        ThrowStatementSyntax @throw)
    {
        var expressionSyntax
            = @throw
                .Expression!;

        return new DocConcat(
            [
                CommentVisitor
                    .OperatorThen(
                        ThrowKeyword
                            .TrimEnd(),
                        @throw
                            .ThrowKeyword,
                        expressionSyntax,
                        ExpressionVisitor
                            .Build(
                                expressionSyntax)),
                new DocText(
                    ";"),
            ]);
    }

    /// <summary>
    /// True for the five jump statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/> to decide where to insert spec § 8 blank lines.
    /// </summary>
    public static bool IsJumpStatement(
        StatementSyntax statement)
        => statement is BreakStatementSyntax
            or ContinueStatementSyntax
            or ReturnStatementSyntax
            or ThrowStatementSyntax
            or YieldStatementSyntax;
}
