using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a constructor declaration. Spec § 4.3 (chop_always parameter
/// list), § 4.5 (Allman braces; <c>: base(...)</c> / <c>: this(...)</c> initializer on
/// its own line indented +1), § 4.6 (block-bodied only).
/// </summary>
/// <remarks>
/// The constructor initializer's argument list is rendered via NormalizeWhitespace as
/// a placeholder; Task 17 (<c>ArgumentListVisitor</c>) replaces this with proper
/// chop_always behavior. Statement bodies and expression bodies throw
/// <see cref="NotImplementedException"/> until Phase C / Task 11 lands
/// <c>BlockVisitor</c>.
/// </remarks>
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
                        constructor.AttributeLists),
                new DocText(
                    HeaderText(
                        constructor)),
                ParameterListVisitor
                    .Build(
                        constructor.ParameterList),
                BuildInitializer(
                    constructor.Initializer),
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
        // Modifiers preserved in author order; Plan 3 normalizes.
        var modifiers
            = constructor.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        constructor
                            .Modifiers
                            .Select(m => m.ValueText))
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

        // Spec § 4.5: `: base(...)` / `: this(...)` on its own line indented +1 from
        // the constructor header. Plan 4 Task 24f gap 3: the initializer's argument
        // list chops exactly like any other argument list (each argument on its own
        // line at +1), via the shared ArgumentListVisitor.
        var keyword
            = initializer
                .ThisOrBaseKeyword
                .ValueText;

        return new DocIndent(
            1,
            new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        $": {keyword}"),
                    ArgumentListVisitor
                        .Build(
                            initializer.ArgumentList),
                ]));
    }
}
