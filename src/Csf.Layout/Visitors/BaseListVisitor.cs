using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type's inheritance list (<c>: A, B, C</c>). Spec § 4.6 — the
/// list always chops onto its own line(s): the leading <c>:</c> sits at +4, the
/// first base type follows after <c>: </c>, and each continuation base sits at +4 —
/// the same one-level indent as the <c>:</c> line, aligned with the colon.
/// </summary>
/// <remarks>
/// Plan 2 / Task 20. The continuation indent is one whole column unit (+4), the same
/// indent as the <c>:</c> line — multiple inheritance needs no extra level past the
/// single indent that already marks the inheritance list. Base type bodies render via
/// <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>
/// since most identifiers/generics fit inline; Task 20's deferred type-reference
/// helper handles the cases where a base spans multiple lines.
/// </remarks>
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
        // The `: First` part sits on the line opened by the leading hard break;
        // every continuation base hard-breaks at the same +4 indent as the `:` line
        // (supplied by the enclosing DocIndent in Build), aligned with the colon.
        //
        // Comments stay where they were: a `// note` after a base's comma (parked on the
        // comma's trailing trivia) ends that line, a comment on its own line above a base
        // (the base's leading trivia) goes on its own line above it, and a `// note` after
        // the last base (its trailing trivia) ends the last line.
        var types
            = baseList
                .Types;

        List<Doc> items
            = new(
                4 + (types.Count - 1) * 5)
            {
                new DocLine(
                    LineMode.Hard),
                CommentVisitor
                    .BuildLeading(
                        baseList.ColonToken),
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
                    new DocLine(
                        LineMode.Hard));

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
        // A base-type call that passes arguments (a record or primary-constructor class
        // forwarding to its base) chops the argument list like every other argument list —
        // chop_always, even for a single argument. A plain base type renders its
        // canonicalized name inline.
        => baseType is PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType
            ? new DocConcat(
                [
                    new DocText(
                        TypeReferenceVisitor
                            .Render(
                                primaryConstructorBaseType.Type)),
                    ArgumentListVisitor
                        .Build(
                            primaryConstructorBaseType.ArgumentList),
                ])
            : new DocText(
                TypeText(
                    baseType));

    private static string TypeText(
        BaseTypeSyntax baseType)
        // BaseTypeSyntax wraps a TypeSyntax; strip the wrapper so the central type
        // renderer canonicalizes the inner type uniformly.
        => baseType is SimpleBaseTypeSyntax simple
            ? TypeReferenceVisitor
                .Render(
                    simple.Type)
            : baseType
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();
}
