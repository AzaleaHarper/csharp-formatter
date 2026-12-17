using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders a type-parameter list (<c>&lt;T, U&gt;</c>): as text via <see cref="Render"/>, or as
/// a list that fits or chops (spec § 3) via <see cref="Build"/>.
/// </summary>
internal static class TypeParameterVisitor
{
    /// <summary>
    /// The list as a Doc: the text <see cref="Render"/> gives while it fits, otherwise one type
    /// parameter per line one level in with <c>&gt;</c> on the last. A list of one never chops,
    /// and a list holding a comment stays text.
    /// </summary>
    public static Doc Build(
        TypeParameterListSyntax? list)
    {
        if (list is null
            || list.Parameters.Count < 2
            || !CanRebuild
                .FromParts(
                    list))
        {
            return new DocText(
                Render(
                    list));
        }

        var parameterDocs
            = list
                .Parameters
                .Select(
                    parameter =>
                        (Doc)new DocText(
                            NormalizedText
                                .FlatText(
                                    parameter)))
                .ToList();

        return ArgumentListVisitor
            .ChoppedOrFlat(
                parameterDocs,
                ArgumentListVisitor.AngleBrackets,
                Render(
                    list));
    }

    public static string Render(
        TypeParameterListSyntax? list)
        => list is null
            ? ""
            : NormalizedText
                .FlatText(
                    list);
}
