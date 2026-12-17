using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a destructor declaration (<c>~Foo()</c>) with Allman braces
/// (spec § 5).
/// </summary>
internal static class DestructorVisitor
{
    public static Doc Build(
        DestructorDeclarationSyntax destructor)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        destructor),
                AttributeVisitor
                    .Build(
                        destructor
                            .AttributeLists),
                new DocText(
                    HeaderText(
                        destructor)),
                ParameterListVisitor
                    .Build(
                        destructor
                            .ParameterList),
                MethodBodyDoc
                    .Build(
                        destructor),
                CommentVisitor
                    .BuildTrailing(
                        destructor),
            ]);
    }

    private static string HeaderText(
        DestructorDeclarationSyntax destructor)
    {
        var modifiers
            = destructor.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        destructor
                            .Modifiers
                            .Select(
                                m => m
                                    .ValueText))
                    + """ """;

        var identifier
            = destructor
                .Identifier
                .IdentifierText();

        return $"{modifiers}~{identifier}";
    }
}
