using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a type declaration. Empty types render inline as
/// <c>[modifiers] class Name { }</c> (spec § 4.5). Plan 2 / Task 6 added the
/// minimal expansion for types with method-only members; Tasks 7/8 added
/// properties and fields; Task 9 added constructors / destructors / events /
/// indexers / operators. Task 10 generalizes the dispatch and adds support for
/// nested types, positional records, and bodyless records.
/// </summary>
/// <remarks>
/// Inter-member blank lines follow spec § 4.8: a blank line is inserted AFTER any
/// member that "has content" (initializer, body statements, or expression body);
/// bare members stack with no blank between them. Task 23 owns the full
/// normalizer; the partial implementation here covers what Tasks 6/7/8/9 emit.
/// Task 20 routes the inheritance list through <see cref="BaseListVisitor"/> so it
/// chops onto its own line per spec § 4.6; type parameter lists still render inline
/// via <c>NormalizeWhitespace</c> since multi-line generic param lists are rare.
/// </remarks>
internal static class TypeVisitor
{
    public static Doc Build(TypeDeclarationSyntax type)
        => new DocConcat([BuildAsMember(type), new DocLine(LineMode.Hard)]);

    /// <summary>
    /// Variant of <see cref="Build"/> that does NOT emit the trailing hard line, for use
    /// when a type appears as a member of another type. The enclosing
    /// <see cref="BuildMemberList"/> places hard lines BETWEEN members; appending one
    /// here would produce a spurious blank line before the closing brace.
    /// </summary>
    public static Doc BuildAsMember(TypeDeclarationSyntax type)
    {
        if (IsBodylessType(type))
        {
            return BuildBodylessType(type);
        }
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

    private static void AppendMemberSeparator(
        List<Doc> docList,
        MemberDeclarationSyntax? previous,
        MemberDeclarationSyntax current,
        bool insideInterface)
    {
        // Hard line BEFORE each member places it on its own line at the indent level
        // set by the enclosing DocIndent. A blank line precedes the member per the
        // grouping rule below (spec § 4.8 / Plan 4 Task 24f gap 2).
        if (MemberBoundaryRequiresBlankLine(previous, current, insideInterface))
        {
            docList.Add(LayoutConstants.BlankLine());
        }
        docList.Add(new DocLine(LineMode.Hard));
    }

    /// <summary>
    /// True when a blank line separates two adjacent members. Plan 4 Task 24f gap 2:
    /// a blank line falls between two members of different kinds, after any member
    /// that has content, and before a function-shaped member (method / constructor /
    /// destructor / operator). Consecutive bare members of the same kind — uninitialized
    /// fields, bare events, bare auto-properties — stack with no blank between them.
    /// Plan 4 Task 24j: inside an interface declaration every pair of consecutive
    /// members is separated by a blank line, so bodyless interface members "breathe"
    /// the same way class members and block statements do.
    /// </summary>
    private static bool MemberBoundaryRequiresBlankLine(
        MemberDeclarationSyntax? previous, MemberDeclarationSyntax current, bool insideInterface)
    {
        if (previous is null)
        {
            return false;
        }
        return insideInterface
            || MemberKind(previous) != MemberKind(current)
            || HasContent(previous)
            || IsFunctionMember(current);
    }

    // A function member earns a surrounding blank only when it carries a body — even
    // an empty `{ }`. A bodyless declaration (interface / abstract method) is a bare
    // member and stacks with its same-kind siblings.
    private static bool IsFunctionMember(MemberDeclarationSyntax member)
        => member is BaseMethodDeclarationSyntax baseMethod
            && (baseMethod.Body is not null || baseMethod.ExpressionBody is not null);

    private static string MemberKind(MemberDeclarationSyntax member) => member switch
    {
        ConstructorDeclarationSyntax => "constructor",
        ConversionOperatorDeclarationSyntax => "operator",
        DelegateDeclarationSyntax => "delegate",
        DestructorDeclarationSyntax => "destructor",
        EnumDeclarationSyntax => "enum",
        EventDeclarationSyntax or EventFieldDeclarationSyntax => "event",
        // An indexer is a property-like member — it groups with properties.
        IndexerDeclarationSyntax or PropertyDeclarationSyntax => "property",
        MethodDeclarationSyntax => "method",
        OperatorDeclarationSyntax => "operator",
        TypeDeclarationSyntax => "type",
        _ => "field",
    };

    private static bool BaseMethodHasContent(BaseMethodDeclarationSyntax member)
        => member.Body is { Statements.Count: > 0 } || member.ExpressionBody is not null;

    private static DocConcat BuildBodylessType(TypeDeclarationSyntax type)
        // A type with no braces and a trailing semicolon — positional bodyless record
        // (`record Point(int X, int Y);`), bodyless record with no params
        // (`record Foo;`), or C# 12 bodyless class/struct (`class C;`). Header + optional
        // params + base list + constraints + semicolon, no Allman block.
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(type),
                AttributeVisitor.Build(type.AttributeLists),
                new DocText(HeaderText(type)),
                BuildPositionalParameters(type),
                BaseListVisitor.Build(type.BaseList),
                ConstraintClauseVisitor.Build(type.ConstraintClauses),
                new DocText(";"),
            ]);

    private static DocConcat BuildEmptyType(TypeDeclarationSyntax type)
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(type),
                AttributeVisitor.Build(type.AttributeLists),
                new DocText(HeaderText(type)),
                BuildPositionalParameters(type),
                BaseListVisitor.Build(type.BaseList),
                new DocText(" { }"),
            ]);

    private static Doc BuildMember(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => FieldVisitor.Build(field),
        ConstructorDeclarationSyntax constructor => ConstructorVisitor.Build(constructor),
        ConversionOperatorDeclarationSyntax conversionOperator => OperatorVisitor.Build(conversionOperator),
        DelegateDeclarationSyntax @delegate => DelegateVisitor.BuildAsMember(@delegate),
        DestructorDeclarationSyntax destructor => DestructorVisitor.Build(destructor),
        EnumDeclarationSyntax @enum => EnumVisitor.BuildAsMember(@enum),
        EventDeclarationSyntax @event => EventVisitor.Build(@event),
        IndexerDeclarationSyntax indexer => IndexerVisitor.Build(indexer),
        MethodDeclarationSyntax method => MethodVisitor.Build(method),
        OperatorDeclarationSyntax @operator => OperatorVisitor.Build(@operator),
        PropertyDeclarationSyntax property => PropertyVisitor.Build(property),
        TypeDeclarationSyntax nestedType => BuildAsMember(nestedType),
        _ => throw new NotImplementedException(
            $"member kind {member.GetType().Name} is Plan 3+ scope"),
    };

    private static DocConcat BuildMemberList(
        SyntaxList<MemberDeclarationSyntax> members, bool insideInterface)
    {
        var docList = new List<Doc>(members.Count * 3);
        MemberDeclarationSyntax? previous = null;
        foreach (var member in members)
        {
            AppendMemberSeparator(docList, previous, member, insideInterface);
            docList.Add(BuildMember(member));
            previous = member;
        }
        return new DocConcat(docList);
    }

    private static Doc BuildPositionalParameters(TypeDeclarationSyntax type)
        // Records carry a positional parameter list; C# 12 added the same shape to
        // class / struct for primary constructors. `TypeDeclarationSyntax.ParameterList`
        // covers all of them — null when absent.
        => type.ParameterList is null
            ? DocEmpty.Instance
            : ParameterListVisitor.Build(type.ParameterList);

    private static DocConcat BuildTypeWithMembers(TypeDeclarationSyntax type)
        // Leading trivia of CloseBraceToken catches directives like `#endregion` that
        // sit between the last member and the class's closing `}`.
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(type),
                AttributeVisitor.Build(type.AttributeLists),
                new DocText(HeaderText(type)),
                BuildPositionalParameters(type),
                BaseListVisitor.Build(type.BaseList),
                ConstraintClauseVisitor.Build(type.ConstraintClauses),
                new DocLine(LineMode.Hard),
                new DocText("{"),
                new DocIndent(1, BuildMemberList(type.Members, type is InterfaceDeclarationSyntax)),
                new DocLine(LineMode.Hard),
                CommentVisitor.BuildLeading(type.CloseBraceToken),
                new DocText("}"),
            ]);

    private static bool EventHasContent(EventDeclarationSyntax @event)
        => AccessorListHasAnyAccessorWithContent(@event.AccessorList);

    private static bool HasContent(MemberDeclarationSyntax member) => member switch
    {
        BaseFieldDeclarationSyntax field => HasInitializedVariable(field),
        BaseMethodDeclarationSyntax baseMethod => BaseMethodHasContent(baseMethod),
        EnumDeclarationSyntax @enum => @enum.Members.Count > 0,
        EventDeclarationSyntax @event => EventHasContent(@event),
        IndexerDeclarationSyntax indexer => IndexerHasContent(indexer),
        PropertyDeclarationSyntax property => PropertyHasContent(property),
        TypeDeclarationSyntax nestedType => nestedType.Members.Count > 0,
        _ => false,
    };

    private static bool HasExplicitRecordCategoryKeyword(TypeDeclarationSyntax type)
        // `record class Foo` / `record struct Foo` carry the second keyword on
        // RecordDeclarationSyntax.ClassOrStructKeyword; plain `record Foo` leaves it
        // as a None-kind token.
        => type is RecordDeclarationSyntax record
            && !record.ClassOrStructKeyword.IsKind(SyntaxKind.None);

    private static bool HasInitializedVariable(BaseFieldDeclarationSyntax field)
        => field.Declaration.Variables.Any(v => v.Initializer is not null);

    private static string HeaderText(TypeDeclarationSyntax type)
    {
        // Modifiers: preserved in author order (Plan 3 normalizes).
        var modifiers = type.Modifiers.Count == 0
            ? ""
            : string.Join(" ", type.Modifiers.Select(m => m.ValueText)) + " ";

        var keyword = KeywordText(type);
        var name = type.Identifier.ValueText;

        // TypeParameterList renders inline via the central renderer — typically fits.
        // Base list is owned by BaseListVisitor (Task 20) so it can chop onto its own
        // line(s).
        var typeParameters = TypeParameterVisitor.Render(type.TypeParameterList);

        return $"{modifiers}{keyword} {name}{typeParameters}";
    }

    private static bool IndexerHasContent(IndexerDeclarationSyntax indexer)
        => indexer.ExpressionBody is not null
            || AccessorListHasAnyAccessorWithContent(indexer.AccessorList);

    private static bool IsBodylessType(TypeDeclarationSyntax type)
        // Roslyn represents a missing brace pair via SyntaxKind.None (NOT IsMissing,
        // which is reserved for the parse-recovery "I expected this token" case). A
        // bodyless declaration has no braces and a semicolon terminator: positional
        // record, bodyless record, or C# 12 `class C;` / `struct C;`.
        => type.OpenBraceToken.IsKind(SyntaxKind.None);

    private static string KeywordText(TypeDeclarationSyntax type)
    {
        if (!HasExplicitRecordCategoryKeyword(type))
        {
            return type.Keyword.ValueText;
        }
        var record = (RecordDeclarationSyntax)type;
        return $"{record.Keyword.ValueText} {record.ClassOrStructKeyword.ValueText}";
    }

    private static bool PropertyHasContent(PropertyDeclarationSyntax property)
        => property.Initializer is not null
            || property.ExpressionBody is not null
            || AccessorListHasAnyAccessorWithContent(property.AccessorList);
}
