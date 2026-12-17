using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out the type and name of a field, property, event, parameter or local (spec § 6):
/// on one line while it fits, otherwise the name, with what goes with it, on the next line
/// one level in under the whole type. A type too long by itself breaks inside a
/// <c>&lt;...&gt;</c> of two or more arguments and the name goes one level deeper than
/// them; a parameter's name never moves; an <c>= value</c> or <c>=&gt; body</c> on its own
/// line goes one level deeper than the name.
/// </summary>
/// <remarks>
/// A name whose line would still be too long stays where it is, since moving it gains
/// nothing. Methods, local functions, delegates, operators and indexers never break before
/// their <c>(</c> or <c>[</c>, so their header stays one text. The caller passes what
/// follows the name as <c>afterName</c>, inside the part that moves; an accessor block's
/// braces stay outside it, at the declaration's indent.
/// </remarks>
internal static class DeclarationHeadDoc
{
    /// <summary>
    /// Builds <paramref name="prefix"/> (modifiers and a keyword such as <c>event </c>,
    /// trailing space included), <paramref name="type"/>, a space, <paramref name="name"/>,
    /// then <paramref name="afterName"/>; on one line the text is exactly
    /// <c>prefix + Render(type) + " " + name</c>. With <paramref name="nameStays"/> (a
    /// parameter) the name never moves below the type.
    /// </summary>
    public static Doc Build(
        Doc afterName,
        string name,
        string prefix,
        TypeSyntax type,
        bool nameStays = false)
        => new DocBreakBeforeTail(
            Head: new DocConcat(
                [
                    new DocText(
                        prefix),
                    TypeReferenceVisitor
                        .Build(
                            type),
                ]),
            Tail: new DocConcat(
                [
                    new DocText(
                        name),
                    afterName,
                ]),
            TailStays: nameStays);

    /// <summary>
    /// <see cref="Build"/> when <paramref name="headerText"/>, the normalized header text,
    /// is exactly what the pieces give; otherwise that text as it is (a comment sits between
    /// the pieces, say), followed by <paramref name="afterName"/>.
    /// </summary>
    public static Doc BuildWhenItIsTheText(
        Doc afterName,
        string headerText,
        string name,
        string prefix,
        TypeSyntax type)
        => headerText == $"{prefix}{TypeReferenceVisitor.Render(type)} {name}"
            ? Build(
                afterName,
                name,
                prefix,
                type)
            : new DocConcat(
                [
                    new DocText(
                        headerText),
                    afterName,
                ]);

    /// <summary>The modifiers as the header text writes them: in author order, each followed by a space.</summary>
    public static string ModifiersText(
        Microsoft.CodeAnalysis.SyntaxTokenList modifiers)
        => modifiers.Count == 0
            ? ""
            : string
                .Join(
                    " ",
                    modifiers
                        .Select(
                            modifier => modifier
                                .ValueText))
                + " ";
}
