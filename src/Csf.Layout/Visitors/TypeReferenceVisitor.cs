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
    /// argument list in it that can chop (<see cref="TypeArgumentListDoc.CanChop"/>) is a
    /// fits-or-chop group, nested lists included: <c>Base&lt;Inner&lt;A, B&gt;, C&gt;</c>
    /// first chops its outer list, then an inner one only if its line still does not fit.
    /// </summary>
    public static Doc Build(
        TypeSyntax type)
        => Build(minimumItems: 1, type: type);

    /// <summary>
    /// As <see cref="Build(TypeSyntax)"/>, but only a list of at least
    /// <paramref name="minimumItems"/> arguments chops; a shorter one stays on its line, a
    /// list nested in it still chopping by the same rule. A declaration's type passes 2 (her
    /// ruling, 2026-12-12: "Chop 2+ items only"): <c>IReadOnlyDictionary&lt;</c> above its
    /// two keys' lines, but <c>ILogger&lt;SomeVeryLongClassName&gt;</c> whole.
    /// </summary>
    public static Doc Build(
        int minimumItems,
        TypeSyntax type)
        => type
            .DescendantNodesAndSelf()
            .OfType<TypeArgumentListSyntax>()
            .Any(list => ChopsWith(minimumItems, list))
            ? BuildWithLists(
                minimumItems,
                type)
            : new DocText(
                Render(
                    type));

    private static bool ChopsWith(
        int minimumItems,
        TypeArgumentListSyntax typeArguments)
        => typeArguments.Arguments.Count >= minimumItems
            && TypeArgumentListDoc
                .CanChop(
                    typeArguments);

    private static Doc BuildWithLists(
        int minimumItems,
        TypeSyntax type)
        => type switch
        {
            GenericNameSyntax generic when ChopsWith(
                minimumItems,
                generic.TypeArgumentList) =>
                new DocConcat(
                    [
                        new DocText(
                            generic
                                .Identifier
                                .Text),
                        TypeArgumentListDoc
                            .Build(
                                linePrefix: "",
                                minimumItems: minimumItems,
                                typeArguments: generic.TypeArgumentList),
                    ]),
            // Too few arguments to chop, but one of them holds a list that may: the list
            // stays on its line, each argument built in turn.
            GenericNameSyntax generic when TypeArgumentListDoc
                .CanChop(
                    generic.TypeArgumentList) =>
                new DocConcat(
                    [
                        new DocText(
                            $"{generic.Identifier.Text}<"),
                        new DocConcat(
                            generic
                                .TypeArgumentList
                                .Arguments
                                .Select(
                                    (argument, index) =>
                                        (Doc)new DocConcat(
                                            [
                                                new DocText(
                                                    index == 0
                                                        ? ""
                                                        : ", "),
                                                Build(
                                                    minimumItems,
                                                    argument),
                                            ]))
                                .ToList()),
                        new DocText(
                            ">"),
                    ]),
            QualifiedNameSyntax qualified =>
                new DocConcat(
                    [
                        Build(
                            minimumItems,
                            qualified.Left),
                        new DocText(
                            "."),
                        Build(
                            minimumItems,
                            qualified.Right),
                    ]),
            AliasQualifiedNameSyntax aliasQualified =>
                new DocConcat(
                    [
                        new DocText(
                            $"{aliasQualified.Alias.Identifier.Text}::"),
                        Build(
                            minimumItems,
                            aliasQualified.Name),
                    ]),
            NullableTypeSyntax nullable =>
                new DocConcat(
                    [
                        Build(
                            minimumItems,
                            nullable.ElementType),
                        new DocText(
                            "?"),
                    ]),
            ArrayTypeSyntax array =>
                new DocConcat(
                    [
                        Build(
                            minimumItems,
                            array.ElementType),
                        new DocText(
                            RankText(
                                array)),
                    ]),
            PointerTypeSyntax pointer =>
                new DocConcat(
                    [
                        Build(
                            minimumItems,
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
