using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The type and name of a field, property, event, parameter or local (her rulings, 2026-12-12,
/// wrap to 80; locals 2026-12-13; a parameter's name never moves, 2026-12-14: it stays beside
/// its type, which still breaks inside a <c>&lt;...&gt;</c> when too long by itself): on one
/// line while it fits; otherwise the name, and what
/// goes with it on its line, on the next line one level in, the type kept whole above it. A
/// type too long by itself breaks inside a <c>&lt;...&gt;</c> of two or more items, one item
/// per line, and the name goes one level deeper than the items; a list of one item never
/// breaks (<see cref="TypeArgumentListDoc.CanChop"/>). A name whose line would still be too
/// long stays where it is: moving it gains nothing (so a plain <c>var</c>, one indent wide,
/// never moves its name). See <see cref="DocBreakBeforeTail"/>.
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
/// text. What continues the name's line, an <c>= value</c> or <c>=&gt; body</c> line, goes
/// one level deeper than the name's line: one level in from the declaration while the name
/// is on the type's line, one level in from the name once it moved below the type (her
/// ruling 2026-12-13: "that = should be indented to the right more for the name"). The
/// caller passes it as the <c>afterName</c> of <see cref="Build"/>, inside the part that
/// moves; an accessor block's braces stay outside it, at the declaration's indent.
/// <code>
///         OrchardHarvestPredictionComposite
///             expectedOrchardHarvestPredictionComposite
///                 = CreateAggregate();
/// </code>
/// </summary>
internal static class DeclarationHeadDoc
{
    /// <summary>
    /// <paramref name="prefix"/> (modifiers and a keyword such as <c>event </c>, with its
    /// trailing space, or empty), <paramref name="type"/>, a space, <paramref name="name"/>
    /// (with an explicit interface glued to it), then <paramref name="afterName"/>. On one
    /// line its text is exactly <c>prefix + Render(type) + " " + name</c>, the text the
    /// header was before. With <paramref name="nameStays"/> (a parameter), the name never
    /// moves below the type (see <see cref="DocBreakBeforeTail.TailStays"/>).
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
    /// <see cref="Build"/> when <paramref name="headerText"/>, the header as the source has it
    /// with canonical spacing, is exactly the text the pieces give
    /// (<c>prefix + Render(type) + " " + name</c>); otherwise <paramref name="headerText"/> as
    /// it is (a comment between the pieces, say), followed by <paramref name="afterName"/>.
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
                        .Select(modifier => modifier.ValueText))
                + " ";
}
