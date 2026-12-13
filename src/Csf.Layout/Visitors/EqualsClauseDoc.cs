using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared layout for the <c>= value</c> clause of an assignment or an initialized
/// declaration. Spec § 4.9 — single space around <c>=</c>. Plan 4 / Task 24c adds the
/// wrapping form: the operator moves onto its own continuation line, indented one level
/// past the assignment target.
/// </summary>
/// <remarks>
/// The wrapped shape is:
/// <code>
/// target
///     = value;
/// </code>
/// — <c>target</c> stays on its line; <c>= value</c> (and the caller's trailing
/// <c>;</c>) sit one indent level deeper.
/// <para>
/// <see cref="BuildInline"/> is the flat <c>target = value</c> form; <see cref="BuildWrapped"/>
/// is the broken form. <see cref="BuildClause"/> picks between them: Plan 4 Task 24h — a
/// declaration or an assignment statement wraps the <c>=</c> iff its right-hand side wraps
/// under the unified rule (<see cref="ExpressionWrapping.Wraps"/>); there is no
/// "declarations always wrap" special case. A <c>Member = value</c> entry inside <c>{ }</c>
/// initializer braces never wraps and so never reaches this helper's wrapped form. The
/// <paramref name="operatorText"/> is <c>=</c> for a declaration and the compound token
/// (<c>+=</c>, <c>??=</c>, …) for an assignment.
/// </remarks>
internal static class EqualsClauseDoc
{
    /// <summary>
    /// Builds the <c>= value</c> clause for an initialized declaration or an assignment,
    /// choosing the shape from the right-hand side. Plan 4 Task 24h: the <c>=</c> moves
    /// onto its own continuation line iff the right-hand side wraps under the unified rule
    /// (<see cref="ExpressionWrapping.Wraps"/>) — a 2+-link chain, a 2+-operator binary,
    /// a conditional, a switch expression. A simple right-hand side (a literal, an
    /// identifier, a single member access, a single-operator binary, a lambda whose body
    /// does not wrap) keeps the whole <c>target = value</c> inline. There is no
    /// "declarations always wrap" special case.
    /// </summary>
    public static Doc BuildClause(
        EqualsValueClauseSyntax equalsValueClause,
        string operatorText,
        Doc target)
    {
        var expressionSyntax
            = equalsValueClause
                .Value;

        // An own-line comment parked in the `=` token's LEADING trivia
        // (`name`⏎`// note`⏎`= value`) is dropped unless it is emitted here — the
        // round-trip guard rejects the lost comment and keeps the file original (#238).
        var doc
            = CommentVisitor
                .BuildLeading(
                    equalsValueClause.EqualsToken);

        // A collection-expression value renders block form: the `=` stays inline
        // on the target line and `[ … ]` opens below it as an Allman block. The
        // `=` is never moved onto its own line for `[ … ]` — `target` ⏎ `=` ⏎ `[`
        // reads as three stranded lines; `target =` ⏎ `[` is the intended shape.
        if (expressionSyntax is CollectionExpressionSyntax
            {
                Elements.Count: > 0
            } collectionExpression)
        {
            DocConcat collectionBlock
                = new(
                    [
                        CollectionExpressionVisitor
                            .BuildBlock(
                                collectionExpression),
                        CommentVisitor
                            .OwnedTrailingComment(
                                collectionExpression),
                    ]);

            // A leading comment on `=` cannot sit on the inline `target = [` line; wrap so
            // the comment keeps its own line. No comment (the common case) → the inline
            // collection shape, unchanged.
            return doc is DocEmpty
                ? BuildInline(
                    operatorText: operatorText,
                    operatorToken: equalsValueClause.EqualsToken,
                    target: target,
                    value: collectionBlock,
                    valueNode: collectionExpression,
                    valueOpensItsOwnLine: true)
                : BuildWrapped(
                    leadingComment: doc,
                    operatorText: operatorText,
                    operatorToken: equalsValueClause.EqualsToken,
                    target: target,
                    value: collectionBlock,
                    valueNode: collectionExpression,
                    valueOpensItsOwnLine: true);
        }

        // Every initialized declaration / assignment statement puts `=` on its own
        // continuation line — even a short right-hand side. The only inline `=`s are a
        // list/collection initializer (handled above) and a property set inside `{ }`
        // initializer braces, which never reaches this helper.
        return BuildWrapped(
            doc,
            operatorText,
            equalsValueClause.EqualsToken,
            target,
            ExpressionVisitor
                .BuildBodyLevelInline(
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
        SyntaxNode valueNode,
        bool valueOpensItsOwnLine = false)
        => new DocConcat(
            [
                target,
                new DocText(
                    " "),
                CommentVisitor
                    .OperatorThen(
                        operatorText,
                        operatorToken,
                        valueNode,
                        value,
                        valueOpensItsOwnLine),
            ]);

    /// <summary>
    /// Broken form with an own-line <paramref name="leadingComment"/> rendered on its own
    /// line between <paramref name="target"/> and the <c>= value</c> continuation — the
    /// comment Roslyn parks in the <c>=</c> token's leading trivia. <paramref name="leadingComment"/>
    /// is <see cref="DocEmpty"/> when there is no such comment, leaving the shape identical
    /// to the plain wrapped form.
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
        SyntaxNode valueNode,
        bool valueOpensItsOwnLine = false)
        => BuildWrapped(
            leadingComment,
            CommentVisitor
                .OperatorThen(
                    operatorText,
                    operatorToken,
                    valueNode,
                    value,
                    valueOpensItsOwnLine),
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
        => BuildWrapped(DocEmpty.Instance, operatorText, target, value);
}
