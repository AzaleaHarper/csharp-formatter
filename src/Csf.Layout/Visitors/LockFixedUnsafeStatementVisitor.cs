using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for <c>fixed</c>, <c>lock</c> and <c>unsafe</c> statements: a header and an
/// Allman-braced body (spec § 5).
/// </summary>
/// <remarks>
/// A bare <c>fixed</c>/<c>lock</c> body reaches here only when it straddles a conditional
/// directive (<see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> braces every other
/// one), and <see cref="EmbeddedStatementDoc"/> renders it bare. An <c>unsafe</c> statement
/// always has a block body, so it has no bare case.
/// </remarks>
internal static class LockFixedUnsafeStatementVisitor
{
    public static Doc Build(
        StatementSyntax statement)
        => statement switch
        {
            FixedStatementSyntax @fixed => BuildHeaderedBody(
                @fixed.Statement,
                @fixed),
            LockStatementSyntax @lock => BuildHeaderedBody(
                @lock.Statement,
                @lock),
            UnsafeStatementSyntax @unsafe => BuildUnsafe(
                @unsafe),
            _ =>
                throw new ArgumentException(
                    $"LockFixedUnsafeStatementVisitor does not handle {statement.GetType().Name}",
                    nameof(statement)),
        };

    private static DocConcat BuildHeaderedBody(
        StatementSyntax body,
        StatementSyntax statement)
        => new DocConcat(
            [
                HeaderDoc(
                    statement),
                BuildBracedBody(
                    body)
            ]);

    private static DocConcat HeaderDoc(
        StatementSyntax statement)
        => statement switch
        {
            LockStatementSyntax @lock =>
                new DocConcat(
                    [
                        new DocText(
                            "lock "),
                        ConditionDoc
                            .Build(
                                @lock.OpenParenToken,
                                @lock.Expression),
                    ]),
            FixedStatementSyntax
            {
                Declaration.Variables: [
                    ..,

                    {
                        Initializer.Value: var lastValue
                    }
                ]
            } @fixed =>
                new DocConcat(
                    [
                        new DocText(
                            $"fixed ({NormalizedText.SafeFlatText(@fixed.Declaration)}"),
                        CommentVisitor
                            .OwnedTrailingComment(
                                lastValue),
                        new DocText(
                            ")"),
                    ]),
            _ =>
                throw new ArgumentException(
                    $"HeaderDoc does not handle {statement.GetType().Name}",
                    nameof(statement)),
        };

    private static Doc BuildBracedBody(
        StatementSyntax body)
    {
        return EmbeddedStatementDoc
            .Build(
                body);
    }

    private static DocConcat BuildUnsafe(
        UnsafeStatementSyntax @unsafe)
        => new DocConcat(
            [
                new DocText(
                    "unsafe"),
                BlockVisitor
                    .Build(
                        @unsafe.Block)
            ]);

    /// <summary>
    /// True for the three statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 8 blank-line-before-block).
    /// </summary>
    public static bool IsLockFixedUnsafe(
        StatementSyntax statement)
        => statement is FixedStatementSyntax
            or LockStatementSyntax
            or UnsafeStatementSyntax;
}
