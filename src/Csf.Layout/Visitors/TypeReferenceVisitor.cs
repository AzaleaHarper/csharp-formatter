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
/// <c>(int X, string Y)</c>) and stay inline. The <see cref="Build"/> entry point
/// exists so future work can chop overflowing generic arg lists; callsites that
/// only need text continue to use <see cref="Render"/>.
/// </remarks>
internal static class TypeReferenceVisitor
{
    public static Doc Build(
        TypeSyntax type)
        => new DocText(
            Render(
                type));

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
                    .NormalizeWhitespace()
                    .ToFullString()
                    .Trim(),
        };

    private static string RenderArray(
        ArrayTypeSyntax array)
    {
        System.Text.StringBuilder stringBuilder
            = new(
                Render(
                    array
                        .ElementType));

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
}
