using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a property accessor list. Spec § 4.6 (auto-property
/// <c>{ get; set; }</c> stays inline; accessor expression body wraps before
/// <c>=&gt;</c>) and § 4.10 (accessor block uses Allman). Distinguishes the
/// auto-property case (no accessor has a body) from the multi-line case
/// (at least one accessor has an expression or block body).
/// </summary>
/// <remarks>
/// Non-empty accessor block bodies and accessor-level attributes throw
/// <see cref="NotImplementedException"/> — same staging as <see cref="MethodVisitor"/>.
/// Statement support arrives with <c>BlockVisitor</c> in Plan 2 / Task 11; accessor
/// attributes are Phase B scope. The visitor does NOT emit a leading or trailing
/// newline; <see cref="PropertyVisitor"/> arranges separation.
/// </remarks>
internal static class AccessorListVisitor
{
    public static Doc Build(AccessorListSyntax accessorList)
    {
        RejectUnsupportedAccessors(accessorList);

        if (IsAutoPropertyList(accessorList))
        {
            return BuildAutoInline(accessorList);
        }
        return BuildMultiLine(accessorList);
    }

    private static string AccessorPrefix(AccessorDeclarationSyntax accessor)
    {
        // Modifiers (e.g. `private`) preserved in author order; Plan 3 / Task 20 normalizes.
        var modifiers = accessor.Modifiers.Count == 0
            ? ""
            : string.Join(" ", accessor.Modifiers.Select(m => m.ValueText)) + " ";
        return $"{modifiers}{accessor.Keyword.ValueText}";
    }

    private static DocConcat BuildAccessor(AccessorDeclarationSyntax accessor)
    {
        var prefix = AccessorPrefix(accessor);
        if (HasExpressionBody(accessor))
        {
            return BuildExpressionBodiedAccessor(accessor, prefix);
        }
        if (IsAutoAccessor(accessor))
        {
            return BuildAutoAccessor(prefix);
        }
        return BuildEmptyBlockAccessor(prefix);
    }

    private static DocConcat BuildAccessorList(SyntaxList<AccessorDeclarationSyntax> accessors)
    {
        var docList = new List<Doc>(accessors.Count * 2);
        foreach (var accessor in accessors)
        {
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(BuildAccessor(accessor));
        }
        return new DocConcat(docList);
    }

    private static DocConcat BuildAutoAccessor(string prefix)
        // `prefix;` on its own line. Reachable only in the multi-line branch when one
        // accessor has a body and another is bare (e.g. `{ get => 0; set; }`).
        => new DocConcat([new DocText($"{prefix};")]);

    private static DocText BuildAutoInline(AccessorListSyntax accessorList)
    {
        // Auto-property: each accessor is (modifiers +) keyword + semicolon. Render
        // inline as ` { get; private set; }` beside the header.
        var fragments = accessorList.Accessors
            .Select(a => $"{AccessorPrefix(a)};")
            .ToList();
        return new DocText($" {{ {string.Join(" ", fragments)} }}");
    }

    private static DocConcat BuildEmptyBlockAccessor(string prefix)
        // `prefix\n{\n}` — Allman empty body. Indent comes from the enclosing
        // DocIndent in BuildMultiLine.
        => new DocConcat(
            [
                new DocText(prefix),
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static DocConcat BuildExpressionBodiedAccessor(AccessorDeclarationSyntax accessor, string prefix)
    {
        var expressionBody = accessor.ExpressionBody!;
        var expressionText = expressionBody.Expression.NormalizeWhitespace().ToFullString().Trim();
        var arrowLine = new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText($"=> {expressionText};"),
            ]);
        return new DocConcat(
            [
                new DocText(prefix),
                new DocIndent(1, arrowLine),
            ]);
    }

    private static DocConcat BuildMultiLine(AccessorListSyntax accessorList)
        // Allman braces around the accessor list, each accessor indented +1 from the
        // property header's indent.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildAccessorList(accessorList.Accessors)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static bool HasAttributes(AccessorDeclarationSyntax accessor)
        => accessor.AttributeLists.Count > 0;

    private static bool HasExpressionBody(AccessorDeclarationSyntax accessor)
        => accessor.ExpressionBody is not null;

    private static bool HasNonEmptyBody(AccessorDeclarationSyntax accessor)
        => accessor.Body is { Statements.Count: > 0 };

    private static bool IsAutoAccessor(AccessorDeclarationSyntax accessor)
        => accessor.Body is null && accessor.ExpressionBody is null;

    private static bool IsAutoPropertyList(AccessorListSyntax accessorList)
        => accessorList.Accessors.All(IsAutoAccessor);

    private static void RejectUnsupportedAccessors(AccessorListSyntax accessorList)
    {
        foreach (var accessor in accessorList.Accessors)
        {
            RejectUnsupportedSingleAccessor(accessor);
        }
    }

    private static void RejectUnsupportedSingleAccessor(AccessorDeclarationSyntax accessor)
    {
        if (HasAttributes(accessor))
        {
            // Silently dropping accessor-level attributes would corrupt the round-trip.
            throw new NotImplementedException("accessor attributes are Phase B scope");
        }
        if (HasNonEmptyBody(accessor))
        {
            throw new NotImplementedException("body content is Phase C scope");
        }
    }
}
