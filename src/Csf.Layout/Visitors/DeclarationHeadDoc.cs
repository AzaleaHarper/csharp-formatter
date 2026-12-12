using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The type and name of a field, property, event or parameter (her rulings, 2026-12-12, wrap
/// to 80): on one line while it fits; otherwise the name, and what goes with it on its line,
/// on the next line one level in, the type kept whole above it. A type too long by itself
/// breaks inside a <c>&lt;...&gt;</c> of two or more items, one item per line, and the name
/// goes one level deeper than the items; a list of one item never breaks
/// (<see cref="TypeReferenceVisitor.Build(int, TypeSyntax)"/>). A name whose line would still
/// be too long stays where it is: moving it gains nothing. See <see cref="DocBreakBeforeTail"/>.
/// <code>
///     private readonly IMappingDefinition&lt;CustomerStateDefinition&gt;
///         _customerStateMappingDefinition;
///
///     private readonly IReadOnlyDictionary&lt;
///         CustomerStateDefinitionKey,
///         CustomerStateDefinitionValue&gt;
///             _customerStates;
/// </code>
/// Methods, local functions, delegates, operators and indexers never break before their
/// <c>(</c> or <c>[</c> ("Methods never get chopped until the '('"): their header stays one
/// text. What follows the name on later lines (an accessor list, an <c>=</c> or <c>=&gt;</c>
/// line) keeps the declaration's own indent.
/// </summary>
internal static class DeclarationHeadDoc
{
    /// <summary>
    /// <paramref name="prefix"/> (modifiers and a keyword such as <c>event </c>, with its
    /// trailing space, or empty), <paramref name="type"/>, a space, <paramref name="name"/>
    /// (with an explicit interface glued to it), then <paramref name="afterName"/>. On one
    /// line its text is exactly <c>prefix + Render(type) + " " + name</c>, the text the
    /// header was before.
    /// </summary>
    public static Doc Build(
        Doc afterName,
        string name,
        string prefix,
        TypeSyntax type)
        => new DocBreakBeforeTail(
            Head: new DocConcat(
                [
                    new DocText(
                        prefix),
                    TypeReferenceVisitor
                        .Build(
                            minimumItems: 2,
                            type: type),
                ]),
            Tail: new DocConcat(
                [
                    new DocText(
                        name),
                    afterName,
                ]));

    /// <summary>The modifiers as the header text writes them: in author order, each followed by a space.</summary>
    public static string ModifiersText(
        Microsoft.CodeAnalysis.SyntaxTokenList modifiers)
        => modifiers.Count == 0
            ? ""
            : string
                .Join(
                    " ",
                    modifiers
                        .Select(modifier => modifier.ValueText))
                + " ";
}
