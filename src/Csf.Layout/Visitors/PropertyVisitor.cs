using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a property declaration. Spec § 4.6 (property <c>=&gt;</c> at line
/// start, on its own line below the header) and § 4.10 (accessor block uses Allman).
/// Three shapes:
/// <list type="bullet">
///   <item>Expression-bodied: <c>public Guid Id =&gt; ...;</c> — header on its own line,
///     <c>=&gt; expr;</c> indented +1.</item>
///   <item>Auto-property accessor list: <c>{ get; set; }</c> stays inline beside the
///     header.</item>
///   <item>Multi-line accessor list: header on its own line, Allman <c>{ }</c> with each
///     accessor indented +1, delegated to <see cref="AccessorListVisitor"/>.</item>
/// </list>
/// </summary>
/// <remarks>
/// Block-bodied accessors with statements throw <see cref="NotImplementedException"/>
/// — same staging as <see cref="MethodVisitor"/>; full support arrives with
/// <c>BlockVisitor</c> in Plan 2 / Task 11. Property initializers (<c>= 0;</c>) are
/// preserved via <c>NormalizeWhitespace</c> as a placeholder; expression handling
/// is later.
/// </remarks>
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
                new DocText(
                    HeaderText(
                        property)),
                BuildBody(
                    property),
                CommentVisitor
                    .BuildTrailing(
                        property),
            ]);
    }

    private static string HeaderText(
        PropertyDeclarationSyntax property)
    {
        // Modifiers preserved in author order; Plan 3 normalizes.
        var modifiers
            = property.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        property
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var type
            = TypeReferenceVisitor
                .Render(
                    property.Type);

        // An explicitly-implemented interface member qualifies the name with the
        // interface: `string IPolicy.Name`. Dropping it silently changes the member
        // from an interface implementation to an ordinary property.
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    property.ExplicitInterfaceSpecifier);

        var identifier
            = property
                .Identifier
                .ValueText;

        return $"{modifiers}{type} {explicitInterface}{identifier}";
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

    private static Doc BuildInitializerSuffix(
        PropertyDeclarationSyntax property)
    {
        if (!HasInitializer(
            property))
        {
            return DocEmpty.Instance;
        }

        // A wrapping initializer value (#305 ruling, 2026-08-28: an argument
        // list with a structurally complex argument, a chopping chain, a
        // compound binary) routes through the expression visitors so it chops
        // — the flat text path rendered `{ get; } = Factory.Make(new X(...))`
        // to any width. A non-wrapping value keeps the flat text render while its
        // line fits.
        if (ExpressionWrapping.Wraps(property.Initializer!.Value))
        {
            return new DocIndent(
                1,
                new DocConcat(
                    [
                        new DocLine(
                            LineMode.Hard),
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
                .SafeNormalizedText(
                    property.Initializer)
                .Trim();

        // A property initializer's `=` breaks onto its own continuation line, like a
        // field or local declaration's `=`:  `public int X { get; }` ⏎ `    = value;`.
        // The value stays on that line while the line fits (FlatWhileItFits).
        return new DocIndent(
            1,
            new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    FlatWhileItFits
                        .Build(
                            property.Initializer,
                            new DocText(
                                initializerText),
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
}
