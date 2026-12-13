using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Central renderer for type references — the type expressions that appear in return
/// types, property types, field types, parameter types, cast targets, base types,
/// pattern types, etc. Consolidates the <c>NormalizeWhitespace().ToFullString().Trim()</c>
/// pattern that ~12 visitors were duplicating. Spec § 4.3 — generic args
/// fits-or-chop (Doc form via <see cref="Build"/>); inline string form via
/// <see cref="Render"/> is the default used by every header-text consumer today.
/// </summary>
/// <remarks>
/// Plan 2 / Task 20. Most type forms are single-token in practice
/// (<c>int</c>, <c>List&lt;int&gt;</c>, <c>int?</c>, <c>int[]</c>, <c>int*</c>,
/// <c>(int X, string Y)</c>) and stay inline. <see cref="Build"/> chops an overflowing
/// generic argument list (wrap to 80, plan family 2) wherever a caller places a Doc;
/// callsites that only need text use <see cref="Render"/>.
/// </remarks>
internal static class TypeReferenceVisitor
{
    /// <summary>
    /// The type as a Doc: the text <see cref="Render"/> gives, except that each generic
    /// argument list in it that can chop (<see cref="TypeArgumentListDoc.CanChop"/>: two or
    /// more arguments) and each tuple type (<see cref="TupleTypeDoc"/>) is a fits-or-chop
    /// group, nested lists included:
    /// <c>Base&lt;Inner&lt;A, B&gt;, C&gt;</c> first chops its outer list, then an inner one
    /// only if its line still does not fit. A list of one stays on its line, a list nested in
    /// it still chopping: <c>Task&lt;IReadOnlyDictionary&lt;</c> above its two keys' lines.
    /// </summary>
    public static Doc Build(
        TypeSyntax type)
        => HoldsAList(
            type)
            ? BuildWithLists(
                type)
            : new DocText(
                Render(
                    type));

    private static Doc BuildWithLists(
        TypeSyntax type)
        => type switch
        {
            GenericNameSyntax generic
                when TypeArgumentListDoc.HoldsAChop(generic.TypeArgumentList) =>
                    new DocConcat(
                        [
                            new DocText(
                                generic
                                    .Identifier
                                    .Text),
                            TypeArgumentListDoc
                                .Build(
                                    generic.TypeArgumentList),
                        ]),
            QualifiedNameSyntax qualified =>
                new DocConcat(
                    [
                        Build(
                            qualified.Left),
                        new DocText(
                            "."),
                        Build(
                            qualified.Right),
                    ]),
            AliasQualifiedNameSyntax aliasQualified =>
                new DocConcat(
                    [
                        new DocText(
                            $"{aliasQualified.Alias.Identifier.Text}::"),
                        Build(
                            aliasQualified.Name),
                    ]),
            NullableTypeSyntax nullable =>
                new DocConcat(
                    [
                        Build(
                            nullable.ElementType),
                        new DocText(
                            "?"),
                    ]),
            ArrayTypeSyntax array =>
                new DocConcat(
                    [
                        Build(
                            array.ElementType),
                        new DocText(
                            RankText(
                                array)),
                    ]),
            TupleTypeSyntax tuple when TupleTypeDoc.CanChop(tuple) =>
                TupleTypeDoc
                    .Build(
                        tuple),
            PointerTypeSyntax pointer =>
                new DocConcat(
                    [
                        Build(
                            pointer.ElementType),
                        new DocText(
                            "*"),
                    ]),
            _ =>
                new DocText(
                    Render(
                        type)),
        };

    private static string RankText(
        ArrayTypeSyntax array)
    {
        System.Text.StringBuilder stringBuilder
            = new();

        foreach (var rankSpecifier in array
                .RankSpecifiers)
        {
            stringBuilder
                .Append(
                    '[')
                .Append(
                    ',',
                    rankSpecifier.Sizes.Count - 1)
                .Append(
                    ']');
        }

        return stringBuilder
            .ToString();
    }

    /// <summary>
    /// True when <paramref name="type"/> holds a list that can chop: a generic argument list
    /// of two or more (<see cref="TypeArgumentListDoc.CanChop"/>) or a tuple type
    /// (<see cref="TupleTypeDoc.CanChop"/>), at any depth.
    /// </summary>
    public static bool HoldsAList(
        TypeSyntax type)
        => type
            .DescendantNodesAndSelf()
            .Any(
                node =>
                    node is TypeArgumentListSyntax typeArguments
                        && TypeArgumentListDoc
                            .CanChop(
                                typeArguments)
                    || node is TupleTypeSyntax tuple
                        && TupleTypeDoc
                            .CanChop(
                                tuple));

    public static string Render(
        TypeSyntax type)
        => type switch
        {
            // Spec § 4.9 ("no space inside []") forbids NormalizeWhitespace's `int[, ]`
            // output for multi-dim arrays. Render arrays manually so the rank specifiers
            // are canonical.
            ArrayTypeSyntax array => RenderArray(
                array),
            // WithoutTrivia first: TypeSyntax is often the first significant child of a
            // member declaration, so its leading trivia carries the declaration's leading
            // comments. NormalizeWhitespace preserves those — leaking them into the
            // rendered type text — and CommentVisitor.BuildLeading then renders them a
            // second time at the enclosing declaration level.
            _ =>
                type
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim(),
        };

    private static string RenderArray(
        ArrayTypeSyntax array)
        => Render(array.ElementType) + RankText(array);
}
