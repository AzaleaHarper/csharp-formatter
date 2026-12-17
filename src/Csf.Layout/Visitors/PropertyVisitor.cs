using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a property declaration: <c>=&gt;</c> at the start of its own line one
/// level in and an auto-property's <c>{ get; set; }</c> inline (spec § 6), an accessor block
/// in Allman braces (spec § 5).
/// </summary>
internal static class PropertyVisitor
{
    public static Doc Build(
        PropertyDeclarationSyntax property)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        property),
                AttributeVisitor
                    .Build(
                        property.AttributeLists),
                HeadAndBody(
                    property),
                CommentVisitor
                    .BuildTrailing(
                        property),
            ]);
    }

    /// <summary>
    /// What continues the name's line (an inline <c>{ get; set; }</c> and its <c>= value</c>,
    /// or the <c>=&gt;</c> line) goes with the name, so a name below a long type takes it one
    /// level deeper (spec § 6); an accessor block's braces stay at the declaration's indent.
    /// </summary>
    private static Doc HeadAndBody(
        PropertyDeclarationSyntax property)
    {
        var body
            = BuildBody(
                property);

        return property
            .ExpressionBody is not null
            || property
                .AccessorList is { } accessorList
                && AccessorListVisitor
                    .IsInlineableAutoPropertyList(
                        accessorList)
            ? HeadDoc(
                afterName: body,
                property: property)
            : new DocConcat(
                [
                    HeadDoc(
                        afterName: DocEmpty.Instance,
                        property: property),
                    body,
                ]);
    }

    private static DocConcat BuildBody(
        PropertyDeclarationSyntax property)
    {
        if (HasExpressionBody(property))
        {
            return BuildExpressionBody(
                property);
        }

        return BuildAccessorListBody(
            property);
    }

    private static bool HasExpressionBody(
        PropertyDeclarationSyntax property)
        => property.ExpressionBody is not null;

    private static DocConcat BuildExpressionBody(
        PropertyDeclarationSyntax property)
    {
        return new DocConcat(
            [
                ExpressionBodyDoc
                    .IndentedArrowLine(
                        property
                            .ExpressionBody!),
                BuildInitializerSuffix(
                    property),
            ]);
    }

    private static DocConcat BuildAccessorListBody(
        PropertyDeclarationSyntax property)
    {
        var accessorListSyntax
            = property
                .AccessorList!;

        var doc
            = AccessorListVisitor
                .Build(
                    accessorListSyntax);

        return new DocConcat(
            [
                doc,
                BuildInitializerSuffix(
                    property)
            ]);
    }

    private static Doc BuildInitializerSuffix(
        PropertyDeclarationSyntax property)
    {
        if (!HasInitializer(
            property))
        {
            return DocEmpty.Instance;
        }

        // A wrapping value goes through the expression visitors so it chops; the flat-text
        // path would render it to any width.
        if (ExpressionWrapping.Wraps(property.Initializer!.Value))
        {
            return new DocIndent(
                1,
                new DocConcat(
                    [
                        DocLine.Hard,
                        new DocText(
                            "= "),
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                property
                                    .Initializer
                                    .Value),
                        new DocText(
                            ";"),
                    ]));
        }

        var initializerText
            = NormalizedText
                .SafeFlatText(
                    property.Initializer);

        // The `=` starts its own continuation line whatever the width (spec § 3).
        return new DocIndent(
            1,
            new DocConcat(
                [
                    DocLine.Hard,
                    FlatWhileItFits
                        .Build(
                            property.Initializer,
                            new DocConcat(
                                [
                                    new DocText(
                                        initializerText),
                                    CommentVisitor
                                        .OwnedTrailingComment(
                                            property
                                                .Initializer
                                                .Value),
                                ]),
                            () =>
                                new DocConcat(
                                    [
                                        new DocText(
                                            "= "),
                                        ExpressionVisitor
                                            .BuildBodyLevelInline(
                                                property
                                                    .Initializer
                                                    .Value)
                                    ])),
                    new DocText(
                        ";"),
                ]));
    }

    private static bool HasInitializer(
        PropertyDeclarationSyntax property)
        => property.Initializer is not null;

    private static Doc HeadDoc(
        Doc afterName,
        PropertyDeclarationSyntax property)
    {
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    property.ExplicitInterfaceSpecifier);

        var identifier
            = property
                .Identifier
                .IdentifierText();

        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        return DeclarationHeadDoc
            .Build(
                afterName: afterName,
                name: $"{explicitInterface}{identifier}",
                prefix: DeclarationHeadDoc
                    .ModifiersText(
                        property.Modifiers),
                type: property.Type);
    }
}
