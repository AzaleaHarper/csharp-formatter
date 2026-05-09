using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration. Empty types render inline as
/// <c>[modifiers] class Name { }</c> (spec § 4.5). Plan 2 / Task 6 adds the
/// minimal expansion for types with method-only members; Tasks 7/8 add
/// properties and fields; Task 9 adds constructors / destructors / events /
/// indexers / operators. Task 10 generalizes the dispatch.
/// </summary>
/// <remarks>
/// Inter-member blank lines follow spec § 4.8: a blank line is inserted AFTER any
/// member that "has content" (initializer, body statements, or expression body);
/// bare members stack with no blank between them. Task 23 owns the full
/// normalizer; the partial implementation here covers what Tasks 6/7/8/9 emit.
/// Generic type parameters, base lists, and constraint clauses are rendered via
/// <c>NormalizeWhitespace</c> as preserved-as-written placeholders — Task 20 takes
/// ownership of that header machinery.
/// </remarks>
internal static class TypeVisitor
{
    /// <summary>
    /// Outdent depth used to render a "bare newline" blank line. Any value larger than
    /// the maximum nesting depth a type can reach in real code suffices; the renderer
    /// clamps the rendered indent to zero.
    /// </summary>
    private const int BlankLineOutdent = 1024;

    public static Doc Build(TypeDeclarationSyntax type)
    {
        if (type.Members.Count == 0)
        {
            return BuildEmptyType(type);
        }

        return BuildTypeWithMembers(type);
    }

    private static bool AccessorHasContent(AccessorDeclarationSyntax accessor)
        => accessor.Body is not null || accessor.ExpressionBody is not null;

    private static bool AccessorListHasAnyAccessorWithContent(AccessorListSyntax? accessorList)
        => accessorList is not null && accessorList.Accessors.Any(AccessorHasContent);

    private static void AppendMemberSeparator(List<Doc> docList, MemberDeclarationSyntax? previous)
    {
        // Hard line BEFORE each member places it on its own line at the indent level
        // set by the enclosing DocIndent. When the preceding member "has content" (per
        // spec § 4.8), prepend a bare-newline blank line. The DocOutdent forces zero
        // indent on the blank line so it does not carry trailing whitespace; Task 23
        // owns the full normalizer that subsumes this partial implementation.
        if (PrecedingMemberRequiresBlankLine(previous))
        {
            docList.Add(new DocOutdent(BlankLineOutdent, new DocLine(LineMode.Hard)));
        }
        docList.Add(new DocLine(LineMode.Hard));
    }

    private static bool BaseMethodHasContent(BaseMethodDeclarationSyntax member)
        => member.Body is { Statements.Count: > 0 } || member.ExpressionBody is not null;

    private static DocConcat BuildEmptyType(TypeDeclarationSyntax type)
        => new DocConcat(
            [
                AttributeVisitor.Build(type.AttributeLists),
                new DocText($"{HeaderText(type)} {{ }}"),
                new DocLine(LineMode.Hard),
            ]);

    private static Doc BuildMember(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => FieldVisitor.Build(field),
        ConstructorDeclarationSyntax constructor => ConstructorVisitor.Build(constructor),
        ConversionOperatorDeclarationSyntax conversionOperator => OperatorVisitor.Build(conversionOperator),
        DestructorDeclarationSyntax destructor => DestructorVisitor.Build(destructor),
        EventDeclarationSyntax @event => EventVisitor.Build(@event),
        IndexerDeclarationSyntax indexer => IndexerVisitor.Build(indexer),
        MethodDeclarationSyntax method => MethodVisitor.Build(method),
        OperatorDeclarationSyntax @operator => OperatorVisitor.Build(@operator),
        PropertyDeclarationSyntax property => PropertyVisitor.Build(property),
        _ => throw new NotImplementedException(
            $"member kind {member.GetType().Name} is Phase B (Task 10) scope"),
    };

    private static DocConcat BuildMemberList(SyntaxList<MemberDeclarationSyntax> members)
    {
        var docList = new List<Doc>(members.Count * 3);
        MemberDeclarationSyntax? previous = null;
        foreach (var member in members)
        {
            AppendMemberSeparator(docList, previous);
            docList.Add(BuildMember(member));
            previous = member;
        }
        return new DocConcat(docList);
    }

    private static DocConcat BuildTypeWithMembers(TypeDeclarationSyntax type)
        => new DocConcat(
            [
                AttributeVisitor.Build(type.AttributeLists),
                new DocText(HeaderText(type)),
                ConstraintClauseVisitor.Build(type.ConstraintClauses),
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildMemberList(type.Members)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
                new DocLine(LineMode.Hard),
            ]);

    private static bool EventHasContent(EventDeclarationSyntax @event)
        => AccessorListHasAnyAccessorWithContent(@event.AccessorList);

    private static bool HasContent(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => HasInitializedVariable(field),
        BaseMethodDeclarationSyntax baseMethod => BaseMethodHasContent(baseMethod),
        EventDeclarationSyntax @event => EventHasContent(@event),
        IndexerDeclarationSyntax indexer => IndexerHasContent(indexer),
        PropertyDeclarationSyntax property => PropertyHasContent(property),
        _ => false,
    };

    private static bool HasInitializedVariable(BaseFieldDeclarationSyntax field)
        => field.Declaration.Variables.Any(v => v.Initializer is not null);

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

    private static bool IndexerHasContent(IndexerDeclarationSyntax indexer)
        => indexer.ExpressionBody is not null
            || AccessorListHasAnyAccessorWithContent(indexer.AccessorList);

    private static bool PrecedingMemberRequiresBlankLine(MemberDeclarationSyntax? previous)
        => previous is not null && HasContent(previous);

    private static bool PropertyHasContent(PropertyDeclarationSyntax property)
        => property.Initializer is not null
            || property.ExpressionBody is not null
            || AccessorListHasAnyAccessorWithContent(property.AccessorList);
}
