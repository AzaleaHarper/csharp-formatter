using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// A generic type argument list, <c>&lt;A, B&gt;</c>, fits-or-chop (spec § 4.3): on one line
/// while that fits, otherwise one argument per line one level in, the closing <c>&gt;</c>
/// on the last one's line, as an argument or parameter list chops
/// (<see cref="ArgumentListVisitor.BuildChopped"/>). Wrap to 80, plan family 2.
/// </summary>
internal static class TypeArgumentListDoc
{
    /// <summary>
    /// The list as a group, each line of the chopped form after the first starting with
    /// <paramref name="linePrefix"/>: a chain link passes its literal indent, as it does
    /// for its argument list. Call only when <see cref="CanChop"/> holds.
    /// </summary>
    public static Doc Build(
        string linePrefix,
        TypeArgumentListSyntax typeArguments)
    {
        var argumentDocs
            = typeArguments
                .Arguments
                .Select(
                    argument =>
                        (Doc)new DocText(
                            TypeReferenceVisitor
                                .Render(
                                    argument)))
                .ToList();

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: ArgumentListVisitor
                    .BuildChopped(
                        argumentDocs: argumentDocs,
                        brackets: (
                            "<",
                            ">"),
                        closeLeading: DocEmpty.Instance,
                        linePrefix: linePrefix,
                        openParenTrailing: DocEmpty.Instance,
                        separatorComments: argumentDocs
                            .Select(_ => (Doc)DocEmpty.Instance)
                            .ToList()),
                WhenFlat: new DocText(
                    typeArguments
                        .WithoutTrivia()
                        .NormalizeSpacing()
                        .ToFullString()
                        .Trim())));
    }

    /// <summary>
    /// True when <paramref name="typeArguments"/> can chop: two or more arguments, none
    /// omitted (<c>typeof(Dictionary&lt;,&gt;)</c>), nothing but whitespace between its
    /// tokens (a comment would have no place in the chopped form), not in an
    /// interpolation hole. Any other list stays the one-line text it always was.
    /// </summary>
    public static bool CanChop(
        TypeArgumentListSyntax typeArguments)
        => typeArguments.Arguments.Count >= 2
            && !typeArguments
                .Arguments
                .Any(argument => argument is OmittedTypeArgumentSyntax)
            && !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    typeArguments);
}
