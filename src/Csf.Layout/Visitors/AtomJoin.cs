using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The 80-column escape every atom join has (spec § 2): where csf keeps an atom or a pair on
/// the line of what comes before it (<c>Id = 1</c>, <c>{ "Accept", accept }</c>,
/// <c>get => _name;</c>), it does so while that line, what follows it included, fits in the
/// width; past it the construct takes the layout it has when it holds no atom.
/// </summary>
internal static class AtomJoin
{
    /// <summary>
    /// <paramref name="joined"/>, the value beside <paramref name="operatorToken"/>, while it
    /// fits in the width, otherwise <paramref name="asAnyOther"/>; where the width cannot
    /// decide (<see cref="WidthDecides"/>), <paramref name="joined"/> as it always was.
    /// </summary>
    public static Doc BesideOperatorWhileItFits(
        Doc joined,
        Doc asAnyOther,
        SyntaxToken operatorToken,
        ExpressionSyntax value)
        => WidthDecides(
            operatorToken,
            value)
        ? WhileItFits(
            joined,
            asAnyOther)
        : joined;

    // The width decides a value beside an operator when it judges the value and no comment
    // follows the operator.
    private static bool WidthDecides(
        SyntaxToken operatorToken,
        ExpressionSyntax value)
        => !operatorToken
            .TrailingTrivia
            .Any(CommentTrivia.IsAnyOrDirective)
        && WidthJudges(value);

    /// <summary>
    /// <paramref name="joined"/> while it fits in the width on its line, otherwise
    /// <paramref name="asAnyOther"/>, the layout the construct takes with a value of parts.
    /// </summary>
    public static DocGroup WhileItFits(
        Doc joined,
        Doc asAnyOther)
        => new(
            Inner: new DocIfBreak(
                WhenBroken: asAnyOther,
                WhenFlat: joined),
            IsAtomJoin: true);

    /// <summary>
    /// True when the width alone can judge <paramref name="node"/> on one line: no comment or
    /// directive in it, at its edges included, and no token of it spanning lines. A comment
    /// ends its line wherever it is written and a token spanning lines has no flat width, so
    /// a join holding either keeps the form it had.
    /// </summary>
    public static bool WidthJudges(
        SyntaxNode node)
        => !node
            .DescendantTrivia()
            .Any(CommentTrivia.IsAnyOrDirective)
        && !NormalizedText.HasMultiLineToken(node);
}
