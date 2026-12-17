using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a generic type argument list in a type (spec § 3): on one line while it fits,
/// otherwise one argument per line one level in with <c>&gt;</c> on the last. Only a type
/// builds it; a generic method call's list stays on its line however long.
/// </summary>
internal static class TypeArgumentListDoc
{
    /// <summary>
    /// The list as a group; a list of one stays on its line with its argument built in turn,
    /// so a list nested in it may chop. Call only when <see cref="HoldsAChop"/> holds.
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

        var argumentDocs
            = typeArguments
                .Arguments
                .Select(
                    TypeReferenceVisitor.Build)
                .ToList();

        return ArgumentListVisitor
            .ChoppedOrFlat(
                argumentDocs,
                ArgumentListVisitor.AngleBrackets,
                NormalizedText
                    .FlatText(
                        typeArguments));
    }

    /// <summary>
    /// True when <paramref name="typeArguments"/> can chop: two or more arguments (a list of
    /// one never chops) and <see cref="CanHoldChops"/>.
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
            .Any(
                argument => argument is OmittedTypeArgumentSyntax)
            && CanRebuild
                .FromParts(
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
