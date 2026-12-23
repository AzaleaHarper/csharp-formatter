using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out the declaration inside a <c>for</c>, <c>using (...)</c> or <c>fixed (...)</c>
/// header (spec § 3, exception 5): the type and the first declarator on the clause's line,
/// every later declarator on a line of its own at that same level, and each <c>= value</c>
/// as <see cref="ValueAfterName"/> lays it out.
/// </summary>
internal static class HeaderDeclarationDoc
{
    /// <summary>
    /// The declaration after a <c>using (</c> or <c>fixed (</c>: one declarator stays on the
    /// keyword's line; several hug the parenthesis as a <c>for</c> header's clauses do, the
    /// first beside it and each later one lined up with it, the caller's <c>)</c> hugging the
    /// last. Past 80 columns, where it fits, and after a comment on the <c>(</c>, the
    /// parenthesis ends its line and the declarators go one level in (spec § 3).
    /// </summary>
    public static Doc AfterOpenParenthesis(
        VariableDeclarationSyntax declaration)
    {
        if (declaration
            .Variables
            .Count
            == 1
            || !CanRebuildFromParts(declaration))
        {
            return Build(declaration);
        }

        DocIndent chopped
            = new(
                1,
                new DocConcat(
                    [
                        DocLine.Hard,
                        Build(declaration),
                    ]));

        return CommentVisitor.HasTrailingComment(
            declaration
                .GetFirstToken()
                .GetPreviousToken())
            ? chopped
            : new DocFirstFit(
                Preferred: new DocAlign(
                    Build(declaration)),
                Fallback: chopped);
    }

    /// <summary>
    /// An assignment initializer of a <c>for</c> header (<c>i = 0</c>): a value written whole
    /// stays beside the operator while its line fits in 80 columns; past it, and for any
    /// other value, the value splits after the operator as a statement's does.
    /// </summary>
    public static Doc Assignment(
        AssignmentExpressionSyntax assignment)
    {
        var wrapped
            = AssignmentVisitor.BuildStatement(assignment);

        if (!Pairs.IsWrittenWhole(assignment.Right)
            || CommentVisitor.HasLeadingCommentOrDirective(
                assignment.OperatorToken))
        {
            return wrapped;
        }

        return AtomJoin.BesideOperatorWhileItFits(
            joined: EqualsClauseDoc.BuildInline(
                assignment
                    .OperatorToken
                    .Text,
                assignment.OperatorToken,
                ExpressionVisitor.Build(assignment.Left),
                ExpressionVisitor.Build(assignment.Right),
                assignment.Right),
            operatorToken: assignment.OperatorToken,
            value: assignment.Right,
            asAnyOther: wrapped);
    }

    public static Doc Build(
        VariableDeclarationSyntax declaration)
    {
        // A comment between the parts has no place in the rebuilt form (spec § 3,
        // exception 7); one inside a value is the value's own layout's to place.
        if (!CanRebuildFromParts(declaration))
        {
            return TextDoc(declaration);
        }

        var variables
            = declaration.Variables;

        return new DocConcat(
            [
                new DocText($"{NormalizedText.FlatText(declaration.Type)} "),
                Declarator(variables[0]),
                LaterDeclarators(variables),
            ]);
    }

    // The identifier's trailing trivia (`var i /* c */ = 0`) is the one place inside a
    // declarator that neither the name nor the `=` clause places.
    private static bool CanRebuildFromParts(
        VariableDeclarationSyntax declaration)
    {
        foreach (var declarator in declaration.Variables)
        {
            if (declarator.ArgumentList is not null
                || CommentVisitor.HasTrailingComment(declarator.Identifier))
            {
                return false;
            }
        }

        ReadOnlySpan<SyntaxNode> declarators
            =
            [
                ..declaration.Variables,
            ];

        return CommentVisitor.HasNothingButWhitespaceInside(
            declaration,
            declarators);
    }

    // The comment after the last value's token is the declaration's outer trivia, which the
    // text drops.
    private static DocConcat TextDoc(
        VariableDeclarationSyntax declaration)
        => new(
            [
                new DocText(
                    NormalizedText.SafeFlatText(declaration)),
                declaration
                    .Variables
                    .Last()
                    .Initializer
                    ?.Value is { } lastValue
                    ? CommentVisitor.OwnedTrailingCommentOfText(lastValue)
                    : DocEmpty.Instance,
            ]);

    private static Doc LaterDeclarators(
        SeparatedSyntaxList<VariableDeclaratorSyntax> variables)
    {
        if (variables.Count == 1)
        {
            return DocEmpty.Instance;
        }

        List<Doc> docs
            = new(
                (variables.Count - 1)
                    * 3);

        for (var index = 1;
             index < variables.Count;
             index++)
        {
            docs.Add(
                new DocText(","));

            docs.Add(DocLine.Hard);

            docs.Add(
                Declarator(variables[index]));
        }

        return new DocConcat(docs);
    }

    private static Doc Declarator(
        VariableDeclaratorSyntax declarator)
    {
        DocText name
            = new(
                declarator
                    .Identifier
                    .IdentifierText());

        return declarator.Initializer is { } initializer
            ? ValueAfterName(
                initializer,
                name)
            : name;
    }

    /// <summary>
    /// <c>name = value</c> on one line where <see cref="ValueAfterName"/> may keep it so (a
    /// value written whole, no comment or directive above the <c>=</c>); otherwise null.
    /// </summary>
    public static Doc? JoinedValueAfterName(
        EqualsValueClauseSyntax initializer,
        Doc name)
        => Pairs.IsWrittenWhole(initializer.Value)
        && !CommentVisitor.HasLeadingCommentOrDirective(initializer.EqualsToken)
        ? EqualsClauseDoc.BuildInline(
            "=",
            initializer.EqualsToken,
            name,
            ExpressionVisitor.Build(initializer.Value),
            initializer.Value)
        : null;

    /// <summary>
    /// The <c>= value</c> after a header declarator's name, or a <c>using var</c>'s: a value
    /// written whole (an atom or a pair: <c>= 0</c>, <c>= list.Count</c>, <c>= n - 1</c>,
    /// <c>= Open()</c>) stays beside the <c>=</c> while its line fits in 80 columns; past it,
    /// and for any other value, the value splits at <c>=</c> as a declaration's does
    /// (<c>var r</c> / <c>    = Open(</c> / <c>        s,</c> / <c>        1)</c>).
    /// </summary>
    public static Doc ValueAfterName(
        EqualsValueClauseSyntax initializer,
        Doc name)
    {
        var wrapped
            = EqualsClauseDoc.BuildClause(
                initializer,
                "=",
                name);

        return JoinedValueAfterName(
            initializer,
            name) is { } joined
            ? AtomJoin.BesideOperatorWhileItFits(
                joined,
                asAnyOther: wrapped,
                operatorToken: initializer.EqualsToken,
                value: initializer.Value)
            : wrapped;
    }
}
