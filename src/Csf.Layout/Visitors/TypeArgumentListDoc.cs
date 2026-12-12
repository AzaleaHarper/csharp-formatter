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
    /// for its argument list. Call only when <see cref="CanChop"/> holds. A list nested in
    /// it chops only with at least <paramref name="minimumItems"/> arguments
    /// (<see cref="TypeReferenceVisitor.Build(int, TypeSyntax)"/>).
    /// </summary>
    public static Doc Build(
        string linePrefix,
        TypeArgumentListSyntax typeArguments,
        int minimumItems = 1)
    {
        // Each argument is itself built by TypeReferenceVisitor.Build, so a list nested in
        // one (`Outer<Inner<A, B>, C>`) chops in its turn, only if its line still does
        // not fit once the outer list has.
        var argumentDocs
            = typeArguments
                .Arguments
                .Select(
                    argument =>
                        TypeReferenceVisitor
                            .Build(
                                minimumItems,
                                argument))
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
    /// True when <paramref name="typeArguments"/> can chop: none of its arguments omitted
    /// (<c>typeof(Dictionary&lt;,&gt;)</c>), nothing but whitespace between its tokens (a
    /// comment would have no place in the chopped form), not in an interpolation hole.
    /// One argument chops too (spec § 4.3: <c>&lt;T&gt;</c> is fits-or-chop), as an
    /// argument list of one does: <c>.AddSingleton&lt;</c> above
    /// <c>ILogger&lt;Service&gt;&gt;()</c>. Any other list stays the one-line text it
    /// always was.
    /// </summary>
    public static bool CanChop(
        TypeArgumentListSyntax typeArguments)
        => typeArguments.Arguments.Count >= 1
            && !typeArguments
                .Arguments
                .Any(argument => argument is OmittedTypeArgumentSyntax)
            && !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    typeArguments);
}
