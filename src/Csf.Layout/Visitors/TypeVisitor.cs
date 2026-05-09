using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration. Empty types render inline as
/// <c>[modifiers] class Name { }</c> (spec § 4.5). Plan 2 / Task 6 adds the
/// minimal expansion for types with method-only members: Allman braces with
/// each member indented one level. Other member kinds (properties, fields, etc.)
/// are still out of scope and throw — Tasks 7/8/9 add them, Task 10 generalizes
/// the dispatch.
/// </summary>
/// <remarks>
/// Inter-member blank lines are NOT emitted here; Phase G / Task 23 normalizes
/// blank-line policy. Generic type parameters, base lists, and constraint clauses
/// are rendered via <c>NormalizeWhitespace</c> as preserved-as-written placeholders
/// — Task 20 takes ownership of that header machinery.
/// </remarks>
internal static class TypeVisitor
{
    public static Doc Build(TypeDeclarationSyntax type)
    {
        if (type.Members.Count == 0)
        {
            return BuildEmptyType(type);
        }

        return BuildTypeWithMembers(type);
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
            // TODO(Task 20): preserved-as-written placeholder; Plan 3 may rewrite.
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(new DocText(clause.NormalizeWhitespace().ToFullString().Trim()));
        }
        return new DocIndent(1, new DocConcat(docList));
    }

    private static DocConcat BuildEmptyType(TypeDeclarationSyntax type)
        => new DocConcat(
            [
                AttributeVisitor.Build(type.AttributeLists),
                new DocText($"{HeaderText(type)} {{ }}"),
                new DocLine(LineMode.Hard),
            ]);

    private static Doc BuildMember(MemberDeclarationSyntax member)
    {
        if (member is MethodDeclarationSyntax method)
        {
            return MethodVisitor.Build(method);
        }
        throw new NotImplementedException(
            $"non-method members ({member.GetType().Name}) are Phase A Tasks 7/8/9 scope");
    }

    private static DocConcat BuildMemberList(SyntaxList<MemberDeclarationSyntax> members)
    {
        var docList = new List<Doc>(members.Count * 2);
        for (var index = 0; index < members.Count; index++)
        {
            // Hard line BEFORE each member places it on its own line at the indent
            // level set by the enclosing DocIndent. Inter-member blank lines are
            // Phase G / Task 23.
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(BuildMember(members[index]));
        }
        return new DocConcat(docList);
    }

    private static DocConcat BuildTypeWithMembers(TypeDeclarationSyntax type)
        => new DocConcat(
            [
                AttributeVisitor.Build(type.AttributeLists),
                new DocText(HeaderText(type)),
                BuildConstraintClauses(type.ConstraintClauses),
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildMemberList(type.Members)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
                new DocLine(LineMode.Hard),
            ]);

    private static string HeaderText(TypeDeclarationSyntax type)
    {
        // Modifiers: preserved in author order (Plan 3 normalizes).
        var modifiers = type.Modifiers.Count == 0
            ? ""
            : string.Join(" ", type.Modifiers.Select(m => m.ValueText)) + " ";

        var keyword = type.Keyword.ValueText;
        var name = type.Identifier.ValueText;

        // TypeParameterList / BaseList: rendered via NormalizeWhitespace as a
        // preserved-as-written placeholder. Task 20 owns generic header layout.
        var typeParameters = type.TypeParameterList is null
            ? ""
            : type.TypeParameterList.NormalizeWhitespace().ToFullString().Trim();
        var baseList = type.BaseList is null
            ? ""
            : " " + type.BaseList.NormalizeWhitespace().ToFullString().Trim();

        return $"{modifiers}{keyword} {name}{typeParameters}{baseList}";
    }
}
