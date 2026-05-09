using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration. Plan 1: empty class/struct/record only — emits
/// `[modifiers] class Name { }` (inline empty body per spec § 4.5). Plan 2 covers
/// types with members.
/// </summary>
internal static class TypeVisitor
{
    public static Doc Build(TypeDeclarationSyntax type)
    {
        if (type.Members.Count != 0)
        {
            throw new NotImplementedException(
                "Non-empty type bodies are Plan 2 scope. Plan 1 only handles empty types.");
        }

        var modifiers = type.Modifiers.Count == 0
            ? ""
            : string.Join(" ", type.Modifiers.Select(m => m.ValueText)) + " ";
        var keyword = type.Keyword.ValueText;
        var name = type.Identifier.ValueText;

        return new DocConcat(
            [
                AttributeVisitor.Build(type.AttributeLists),
                new DocText($"{modifiers}{keyword} {name} {{ }}"),
                new DocLine(LineMode.Hard),
            ]);
    }
}
