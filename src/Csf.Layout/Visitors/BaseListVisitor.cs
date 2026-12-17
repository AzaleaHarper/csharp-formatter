using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a type's base list: the first base on the line after the type
/// name, one level in, and each further base on its own line at the same indent
/// (spec § 3).
/// </summary>
internal static class BaseListVisitor
{
    public static Doc Build(
        BaseListSyntax? baseList)
    {
        if (baseList is null
            || baseList.Types.Count == 0)
        {
            return DocEmpty.Instance;
        }

        return new DocIndent(
            1,
            Body(
                baseList));
    }

    private static DocConcat Body(
        BaseListSyntax baseList)
    {
        var types
            = baseList
                .Types;

        List<Doc> items
            = new(
                4
                    + (types.Count - 1) * 5)
            {
                DocLine.Hard,
                CommentVisitor
                    .BuildLeading(
                        baseList
                            .ColonToken),
                new DocText(
                    ": "),
                CommentVisitor
                    .BuildArgumentLeading(
                        types[0]),
                BaseTypeDoc(
                    types[0]),
            };

        for (
            var typeIndex = 1;
            typeIndex < types.Count;
            typeIndex++)
        {
            items
                .Add(
                    new DocText(
                        ","));

            items
                .Add(
                    CommentVisitor
                        .BuildTrailing(
                            types
                                .GetSeparator(
                                    typeIndex - 1)));

            items
                .Add(
                    DocLine.Hard);

            items
                .Add(
                    CommentVisitor
                        .BuildArgumentLeading(
                            types[typeIndex]));

            items
                .Add(
                    BaseTypeDoc(
                        types[typeIndex]));
        }

        items
            .Add(
                CommentVisitor
                    .BuildTrailing(
                        types[^1]));

        return new DocConcat(
            items);
    }

    private static Doc BaseTypeDoc(
        BaseTypeSyntax baseType)
        => baseType switch
        {
            PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType => new DocConcat(
                [
                    TypeReferenceVisitor
                        .Build(
                            primaryConstructorBaseType
                                .Type),
                    ArgumentListVisitor
                        .Build(
                            primaryConstructorBaseType
                                .ArgumentList),
                ]),
            SimpleBaseTypeSyntax simple => TypeReferenceVisitor
                .Build(
                    simple
                        .Type),
            _ => new DocText(
                NormalizedText
                    .FlatText(
                        baseType)),
        };
}
