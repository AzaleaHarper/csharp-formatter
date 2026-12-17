using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a constructor declaration: the parameter list chops (spec § 3)
/// and a <c>: base(...)</c> or <c>: this(...)</c> initializer takes its own line, one
/// level in (spec § 5).
/// </summary>
internal static class ConstructorVisitor
{
    public static Doc Build(
        ConstructorDeclarationSyntax constructor)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        constructor),
                AttributeVisitor
                    .Build(
                        constructor
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        constructor)),
                ParameterListVisitor
                    .Build(
                        constructor
                            .ParameterList),
                BuildInitializer(
                    constructor
                        .Initializer),
                MethodBodyDoc
                    .Build(
                        constructor),
                CommentVisitor
                    .BuildTrailing(
                        constructor),
            ]);
    }

    private static string HeaderText(
        ConstructorDeclarationSyntax constructor)
    {
        var modifiers
            = constructor.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        constructor
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var identifier
            = constructor
                .Identifier
                .IdentifierText();

        return $"{modifiers}{identifier}";
    }

    private static Doc BuildInitializer(
        ConstructorInitializerSyntax? initializer)
    {
        if (initializer is null)
        {
            return DocEmpty.Instance;
        }

        var keyword
            = initializer
                .ThisOrBaseKeyword
                .ValueText;

        return new DocIndent(
            1,
            new DocConcat(
                [
                    DocLine.Hard,
                    new DocText(
                        $": {keyword}"),
                    ArgumentListVisitor
                        .Build(
                            initializer
                                .ArgumentList),
                ]));
    }
}
