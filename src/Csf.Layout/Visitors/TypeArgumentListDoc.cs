using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// A generic type argument list in a type, <c>&lt;A, B&gt;</c>, fits-or-chop (spec § 4.3): on
/// one line while that fits, otherwise one argument per line one level in, the closing
/// <c>&gt;</c> on the last one's line, as an argument or parameter list chops
/// (<see cref="ArgumentListVisitor.BuildChopped"/>). Wrap to 80, plan family 2. Only a type
/// builds it (a declaration's, a base list's, a constraint's): a generic method call's list
/// stays on its line however long (her ruling, 2026-12-12: "Every generic call").
/// </summary>
internal static class TypeArgumentListDoc
{
    /// <summary>
    /// The list as a group. A list of one stays on its line: <c>&lt;</c>, its argument,
    /// <c>&gt;</c>, the argument built in turn so a list nested in it may chop
    /// (<c>Task&lt;IReadOnlyDictionary&lt;</c> above <c>    A,</c> and <c>    B&gt;&gt;</c>).
    /// Call only when <see cref="HoldsAChop"/> holds.
    /// </summary>
    public static Doc Build(
        TypeArgumentListSyntax typeArguments)
    {
        if (typeArguments.Arguments.Count == 1)
        {
            return new DocConcat(
                [
                    new DocText(
                        "<"),
                    TypeReferenceVisitor
                        .Build(
                            typeArguments
                                .Arguments[0]),
                    new DocText(
                        ">"),
                ]);
        }

        // Each argument is itself built by TypeReferenceVisitor.Build, so a list nested in
        // one (`Outer<Inner<A, B>, C>`) chops in its turn, only if its line still does
        // not fit once the outer list has.
        var argumentDocs
            = typeArguments
                .Arguments
                .Select(
                    TypeReferenceVisitor.Build)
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
                        linePrefix: "",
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
    /// True when <paramref name="typeArguments"/> can chop: two or more arguments (a list of
    /// one stays on its line, her rulings of 2026-12-12: "Chop 2+ items only", and for
    /// calls and base lists "Hmm no one line": <c>.AddSingleton&lt;ILogger&lt;Service&gt;&gt;()</c>
    /// is one line however long), and <see cref="CanHoldChops"/>. Any other list stays the
    /// one-line text it always was.
    /// </summary>
    public static bool CanChop(
        TypeArgumentListSyntax typeArguments)
        => typeArguments.Arguments.Count >= 2
            && CanHoldChops(
                typeArguments);

    /// <summary>
    /// True when <paramref name="typeArguments"/> may be built from its arguments' own Docs:
    /// none of them omitted (<c>typeof(Dictionary&lt;,&gt;)</c>), nothing but whitespace
    /// between its tokens (a comment would have no place in a rebuilt list), not in an
    /// interpolation hole. A list of one that holds it stays on its line while a list nested
    /// in it may chop (<see cref="HoldsAChop"/>).
    /// </summary>
    public static bool CanHoldChops(
        TypeArgumentListSyntax typeArguments)
        => !typeArguments
            .Arguments
            .Any(argument => argument is OmittedTypeArgumentSyntax)
            && !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    typeArguments);

    /// <summary>
    /// True when <paramref name="typeArguments"/> can chop (<see cref="CanChop"/>), or is a
    /// list of one that may be built from its argument (<see cref="CanHoldChops"/>) holding a
    /// list that can, a tuple type included (<c>Task&lt;(A First, B Second)&gt;</c>): what
    /// <see cref="Build"/> takes.
    /// </summary>
    public static bool HoldsAChop(
        TypeArgumentListSyntax typeArguments)
        => CanChop(
            typeArguments)
            || typeArguments.Arguments.Count == 1
                && CanHoldChops(
                    typeArguments)
                && TypeReferenceVisitor
                    .HoldsAList(
                        typeArguments
                            .Arguments[0]);
}
