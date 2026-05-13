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
    public static Doc Build(ConstructorDeclarationSyntax constructor)
    {
        MethodBodyDoc.RejectExpressionBody(constructor, "constructors");

        return new DocConcat(
            [
                CommentVisitor.BuildLeading(constructor),
                AttributeVisitor.Build(constructor.AttributeLists),
                new DocText(HeaderText(constructor)),
                ParameterListVisitor.Build(constructor.ParameterList),
                BuildInitializer(constructor.Initializer),
                MethodBodyDoc.Build(constructor),
                CommentVisitor.BuildTrailing(constructor),
            ]);
    }

    private static Doc BuildInitializer(ConstructorInitializerSyntax? initializer)
    {
        if (initializer is null)
        {
            return DocEmpty.Instance;
        }
        // Spec § 4.5: `: base(...)` / `: this(...)` on its own line indented +1 from
        // the constructor header. The argument list itself is preserved as written via
        // NormalizeWhitespace until Task 17 introduces ArgumentListVisitor.
        var keyword = initializer.ThisOrBaseKeyword.ValueText;
        var argumentList = initializer.ArgumentList.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        return new DocIndent(1, new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText($": {keyword}{argumentList}"),
            ]));
    }

    private static string HeaderText(ConstructorDeclarationSyntax constructor)
    {
        // Modifiers preserved in author order; Plan 3 normalizes.
        var modifiers = constructor.Modifiers.Count == 0
            ? ""
            : string.Join(" ", constructor.Modifiers.Select(m => m.ValueText)) + " ";
        var identifier = constructor.Identifier.ValueText;
        return $"{modifiers}{identifier}";
    }
}
