using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared layout for the <c>= value</c> clause of an assignment or an initialized
/// declaration: the operator (<c>=</c>, or the compound token of an assignment) starts a
/// continuation line one level in whatever the width; a collection-expression value opens
/// <c>[</c> on the line below the operator at that line's level (spec § 3).
/// </summary>
internal static class EqualsClauseDoc
{
    /// <summary>
    /// Builds the <c>= value</c> clause of an initialized declaration or an assignment.
    /// </summary>
    public static Doc BuildClause(
        EqualsValueClauseSyntax equalsValueClause,
        string operatorText,
        Doc target)
    {
        var expressionSyntax
            = equalsValueClause.Value;

        // Roslyn parks an own-line comment written between the name and the `=` in the
        // `=` token's leading trivia; unless it is emitted here the round-trip guard sees
        // a lost comment and leaves the file unformatted.
        var doc
            = CommentVisitor.BuildLeading(
                equalsValueClause.EqualsToken);

        return BuildWrapped(
            doc,
            operatorText,
            equalsValueClause.EqualsToken,
            target,
            ExpressionVisitor.BuildValueAfter(
                equalsValueClause.EqualsToken,
                expressionSyntax),
            expressionSyntax);
    }

    /// <summary>Flat form: <c>target = value</c> on a single line.</summary>
    public static Doc BuildInline(
        string operatorText,
        Doc target,
        Doc value)
        => new DocConcat(
            [
                target,
                new DocText(
                    $" {operatorText} "),
                value,
            ]);

    /// <summary>
    /// <see cref="BuildInline(string, Doc, Doc)"/> where the comments between
    /// <paramref name="operatorToken"/> and <paramref name="valueNode"/> stay where they were
    /// written (<see cref="CommentVisitor.OperatorThen"/>): a <c>//</c> one ends the line.
    /// </summary>
    public static Doc BuildInline(
        string operatorText,
        SyntaxToken operatorToken,
        Doc target,
        Doc value,
        SyntaxNode valueNode)
        => new DocConcat(
            [
                target,
                new DocText(
                    " "),
                CommentVisitor.OperatorThen(
                    operatorText,
                    operatorToken,
                    valueNode,
                    value),
            ]);

    /// <summary>
    /// Wrapped form with <paramref name="leadingComment"/> (the own-line comment Roslyn
    /// parks in the <c>=</c> token's leading trivia, or <see cref="DocEmpty"/>) on its own
    /// line between <paramref name="target"/> and the <c>= value</c> continuation.
    /// </summary>
    public static DocConcat BuildWrapped(
        Doc leadingComment,
        string operatorText,
        Doc target,
        Doc value)
        => BuildWrapped(
            leadingComment,
            new DocConcat(
                [
                    new DocText(
                        $"{operatorText} "),
                    value,
                ]),
            target);

    /// <summary>
    /// <see cref="BuildWrapped(Doc, string, Doc, Doc)"/> where the comments between
    /// <paramref name="operatorToken"/> and <paramref name="valueNode"/> stay where they were
    /// written (<see cref="CommentVisitor.OperatorThen"/>): <c>= /* why */ value</c>, or after
    /// <c>= // why</c> the value on the next line, one level deeper.
    /// </summary>
    public static DocConcat BuildWrapped(
        Doc leadingComment,
        string operatorText,
        SyntaxToken operatorToken,
        Doc target,
        Doc value,
        SyntaxNode valueNode)
        => BuildWrapped(
            leadingComment,
            CommentVisitor.OperatorThen(
                operatorText,
                operatorToken,
                valueNode,
                value),
            target);

    private static DocConcat BuildWrapped(
        Doc leadingComment,
        Doc operatorAndValue,
        Doc target)
        => new DocConcat(
            [
                target,
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            leadingComment,
                            operatorAndValue,
                        ])),
            ]);

    /// <summary>
    /// Broken form: <c>target</c> on its line, <c>= value</c> one indent level deeper.
    /// </summary>
    public static Doc BuildWrapped(
        string operatorText,
        Doc target,
        Doc value)
        => BuildWrapped(
            DocEmpty.Instance,
            operatorText,
            target,
            value);
}
