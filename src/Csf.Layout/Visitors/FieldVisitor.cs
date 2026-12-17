using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a field or an event field (<c>event EventHandler Foo;</c>):
/// an initializer's <c>=</c> starts its own continuation line (spec § 3) and a name that
/// does not fit beside its type goes below it (spec § 6).
/// </summary>
internal static class FieldVisitor
{
    public static Doc Build(
        BaseFieldDeclarationSyntax field)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        field),
                AttributeVisitor
                    .Build(
                        field
                            .AttributeLists),
                BodyDoc(
                    field),
                CommentVisitor
                    .BuildTrailing(
                        field),
            ]);
    }

    private static Doc BodyDoc(
        BaseFieldDeclarationSyntax field)
    {
        if (TryBuildInitializedDoc(
                field) is { } initializedDoc)
        {
            return initializedDoc;
        }

        var bodyText
            = BodyText(
                field);

        if (field.Declaration.Variables.Count == 1
            && field
                .Declaration
                .Variables[0] is
            {
                Initializer: null,
                ArgumentList: null,
            } variable
            && bodyText
                .EndsWith(
                    ';')
            && HeadDoc(
                afterName: DocEmpty.Instance,
                declarator: variable,
                field: field,
                headerText: bodyText[..^1]) is DocBreakBeforeTail headDoc)
        {
            return new DocConcat(
                [
                    headDoc,
                    new DocText(
                        ";"),
                ]);
        }

        return new DocText(
            bodyText);
    }

    private static DocConcat? TryBuildInitializedDoc(
        BaseFieldDeclarationSyntax field)
    {
        if (field.Declaration.Variables.Count != 1)
        {
            return null;
        }

        var variableDeclaratorSyntax
            = field
                .Declaration
                .Variables[0];

        if (variableDeclaratorSyntax
            .Initializer is null
            || variableDeclaratorSyntax
                .ArgumentList is not null)
        {
            return null;
        }

        // The `=` clause goes with the name, so a name below a long type takes it one
        // level deeper (spec § 6).
        var doc
            = HeadDoc(
                afterName: EqualsClauseDoc
                    .BuildClause(
                        variableDeclaratorSyntax
                            .Initializer,
                        "=",
                        DocEmpty.Instance),
                declarator: variableDeclaratorSyntax,
                field: field,
                headerText: HeaderText(
                    variableDeclaratorSyntax,
                    field));

        return new DocConcat(
            [
                doc,
                new DocText(
                    ";"),
            ]);
    }

    /// <summary>
    /// Lays the head out as <see cref="DeclarationHeadDoc"/> does (the name below a long
    /// type) only when its pieces give back exactly <paramref name="headerText"/>;
    /// otherwise the text as it is, so a comment between the pieces is never lost.
    /// </summary>
    private static Doc HeadDoc(
        Doc afterName,
        VariableDeclaratorSyntax declarator,
        BaseFieldDeclarationSyntax field,
        string headerText)
    {
        var prefix
            = DeclarationHeadDoc
                .ModifiersText(
                    field
                        .Modifiers)
                + (field is EventFieldDeclarationSyntax
                    ? "event "
                    : "");

        var name
            = declarator
                .Identifier
                .IdentifierText();

        return DeclarationHeadDoc
            .BuildWhenItIsTheText(
                afterName: afterName,
                headerText: headerText,
                name: name,
                prefix: prefix,
                type: field
                    .Declaration
                    .Type);
    }

    private static string HeaderText(
        VariableDeclaratorSyntax declarator,
        BaseFieldDeclarationSyntax field)
    {
        // Normalizing a copy of the declaration without its initializer covers every
        // optional component (modifiers, generic types) without a one-off builder; the
        // caller glues the `=` clause on in place of the dropped `;`.
        var variableDeclaratorSyntax
            = SyntaxFactory
                .VariableDeclarator(
                    declarator
                        .Identifier);

        var variableDeclarationSyntax
            = field
                .Declaration
                .WithVariables(
                    SyntaxFactory
                        .SingletonSeparatedList(
                            variableDeclaratorSyntax));

        var baseFieldDeclarationSyntax
            = field
                .WithAttributeLists(
                    default)
                .WithDeclaration(
                    variableDeclarationSyntax)
                .WithoutTrivia();

        var withoutInitializer
            = NormalizedText
                .FlatText(
                    baseFieldDeclarationSyntax);

        return withoutInitializer
            .EndsWith(
                ';')
            ? withoutInitializer[..^1]
            : withoutInitializer;
    }

    private static string BodyText(
        BaseFieldDeclarationSyntax field)
    {
        // AttributeVisitor has already emitted the attribute lists. A multi-declarator
        // field may carry a verbatim interpolated string that NormalizeWhitespace
        // corrupts, hence SafeFlatText.
        var baseFieldDeclarationSyntax
            = field
                .WithAttributeLists(
                    default)
                .WithoutTrivia();

        return NormalizedText
            .SafeFlatText(
                baseFieldDeclarationSyntax);
    }
}
