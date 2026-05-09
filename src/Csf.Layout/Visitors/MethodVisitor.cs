using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method declaration. Spec § 4.3 (chop_always parameter list),
/// § 4.5 (Allman braces), § 4.6 (block-bodied only — expression bodies <c>=&gt; expr;</c>
/// are rewritten to <c>{ return expr; }</c> by Plan 3, so this visitor refuses them).
/// Bodies with statements are out of scope until Phase C / Task 11 lands
/// <c>BlockVisitor</c>; this visitor throws for that case.
/// </summary>
/// <remarks>
/// Modifier order, type-parameter list, and constraint clauses are preserved as
/// authored (no rewriting). Plan 3 normalizes modifier order (Task 20). Constraint
/// clauses each render on their own line indented one level below the method header.
/// The visitor does NOT emit a trailing newline; the enclosing <see cref="TypeVisitor"/>
/// arranges separation between members.
/// </remarks>
internal static class MethodVisitor
{
    public static Doc Build(MethodDeclarationSyntax method)
    {
        RejectUnsupportedBody(method);

        return new DocConcat(
            [
                AttributeVisitor.Build(method.AttributeLists),
                new DocText(HeaderText(method)),
                ParameterListVisitor.Build(method.ParameterList),
                BuildConstraintClauses(method.ConstraintClauses),
                BuildBody(method),
            ]);
    }

    private static Doc BuildBody(MethodDeclarationSyntax method)
    {
        if (method.Body is null && method.SemicolonToken.IsKind(SyntaxKind.SemicolonToken))
        {
            return new DocText(";");
        }

        // Empty Allman block: `\n{\n}` at the method's current indent level.
        return new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);
    }

    private static Doc BuildConstraintClauses(SyntaxList<TypeParameterConstraintClauseSyntax> clauses)
    {
        if (clauses.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var docList = new List<Doc>(clauses.Count * 2);
        foreach (var clause in clauses)
        {
            // TODO(Task 20): Plan 2 preserves constraint clauses as written via
            // NormalizeWhitespace; Plan 3 may alphabetize or otherwise rewrite.
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(new DocText(clause.NormalizeWhitespace().ToFullString().Trim()));
        }
        return new DocIndent(1, new DocConcat(docList));
    }

    private static string HeaderText(MethodDeclarationSyntax method)
    {
        // Modifiers: preserved in author order (Plan 3 normalizes).
        var modifiers = method.Modifiers.Count == 0
            ? ""
            : string.Join(" ", method.Modifiers.Select(m => m.ValueText)) + " ";

        // ReturnType / TypeParameterList: NormalizeWhitespace + Trim gives canonical
        // spacing (e.g. `Task<int>` not `Task < int >`). Full handling is Task 20.
        var returnType = method.ReturnType.NormalizeWhitespace().ToFullString().Trim();
        var typeParameters = method.TypeParameterList is null
            ? ""
            : method.TypeParameterList.NormalizeWhitespace().ToFullString().Trim();

        var identifier = method.Identifier.ValueText;
        return $"{modifiers}{returnType} {identifier}{typeParameters}";
    }

    private static void RejectUnsupportedBody(MethodDeclarationSyntax method)
    {
        if (method.ExpressionBody is not null)
        {
            // Spec § 4.6: methods are block-bodied only. The Plan 3 rewriter will
            // convert `=> expr;` to `{ return expr; }` syntactically before layout.
            throw new NotImplementedException(
                "methods may not have expression body per spec § 4.6 (rewriter is Plan 3)");
        }

        if (method.Body is { Statements.Count: > 0 })
        {
            throw new NotImplementedException("body content is Phase C scope");
        }
    }
}
