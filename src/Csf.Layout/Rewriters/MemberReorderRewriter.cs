using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Reorders type members into the spec § 4.7 "newspaper" kind groups, in order:
/// <list type="number">
///   <item>constants (<c>const</c> fields)</item>
///   <item>static fields (every <c>static</c> field, readonly or not)</item>
///   <item>instance fields</item>
///   <item>constructors — including a static constructor — by ascending arity</item>
///   <item>properties and indexers</item>
///   <item>events</item>
///   <item>methods — finalizers, operators and conversion operators sit here too</item>
///   <item>nested types</item>
/// </list>
/// Members are alphabetical within each group; constructors sub-sort by ascending
/// arity. The newspaper rule (§ 4.7 step 3) that interleaves private helpers
/// behind their callers needs a <see cref="SemanticModel"/> and lives in
/// <see cref="Semantic.NewspaperOrderRewriter"/>, which refines the methods group
/// after this pass. A type whose field/property initializer references a sibling
/// member is left untouched — reordering could change initialiser evaluation
/// order (static and instance field-initializer order is semantically
/// significant). Enum members are a positional contract and are never visited.
/// A C# 14 extension block sorts as a nameless nested type and its own members are
/// ordered within it. A C# 15 union's members are ordered like a struct's; its case
/// types are a positional list and stay as written.
/// </summary>
public sealed class MemberReorderRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
    {
        node
            = (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members,
                    KeepsLayout(
                        node.AttributeLists,
                        isValueType: false)));
    }

    // Sorts within the block only: a member's receiver is its block, so it never crosses one.
    public override SyntaxNode? VisitExtensionBlockDeclaration(
        ExtensionBlockDeclarationSyntax node)
    {
        node
            = (ExtensionBlockDeclarationSyntax)base
                .VisitExtensionBlockDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
    {
        node
            = (InterfaceDeclarationSyntax)base
                .VisitInterfaceDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
    {
        node
            = (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members,
                    KeepsLayout(
                        node.AttributeLists,
                        isValueType: node
                            .ClassOrStructKeyword
                            .IsKind(
                                SyntaxKind.StructKeyword))));
    }

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
    {
        node
            = (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members,
                    KeepsLayout(
                        node.AttributeLists,
                        isValueType: true)));
    }

    // A struct's fields are laid out in the order written unless the type says otherwise; a
    // class's only when it asks for it. `[StructLayout(LayoutKind.Auto)]` lets the runtime
    // choose, and `LayoutKind.Explicit` places each field by its own `[FieldOffset]`.
    private static bool KeepsLayout(
        SyntaxList<AttributeListSyntax> attributeLists,
        bool isValueType)
    {
        var layoutKinds
            = attributeLists
                .SelectMany(list => list.Attributes)
                .Where(
                    attribute =>
                        attribute
                            .Name
                            .ToString()
                            .Split(
                                '.')
                            .Last() is "StructLayout"
                                or "StructLayoutAttribute")
                .Select(
                    attribute =>
                        attribute
                            .ArgumentList
                            ?.Arguments
                            .FirstOrDefault()
                            ?.Expression
                            .ToString()
                            .Split('.')
                            .Last()
                            .Trim()
                        ?? "")
                .ToList();

        if (layoutKinds.Count == 0)
        {
            return isValueType;
        }

        return !layoutKinds
            .All(kind => kind is "Auto" or "Explicit");
    }

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
    {
        node
            = (UnionDeclarationSyntax)base
                .VisitUnionDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members,
                    keepsLayout: true));
    }

    private static SyntaxList<MemberDeclarationSyntax> ReorderMembers(
        SyntaxList<MemberDeclarationSyntax> members,
        bool keepsLayout = false)
    {
        if (members.Count < 2)
        {
            return members;
        }

        if (HasCrossReferencingInitializer(members))
        {
            return members;
        }

        if (PreprocessorTrivia.AnyMemberCarriesDirective(members))
        {
            // A `#region` / `#endregion` (or `#if`/`#endif`) pair lives in the
            // leading/trailing trivia of the members it brackets. Reordering would
            // separate the pair and orphan the directives; we leave the type alone.
            return members;
        }

        // OrderBy is stable, so members tying on group/arity/name keep source order.
        var sorted
            = members
                .OrderBy(
                    GroupOf)
                .ThenBy(
                    ArityOf)
                .ThenBy(
                    NameKeyOf,
                    StringComparer.Ordinal)
                .ToList();

        // A sequential type's instance fields are its memory layout, in the order written.
        if (keepsLayout
            && !members
                .Where(
                    IsInstanceStorage)
                .SequenceEqual(
                    sorted
                        .Where(
                            IsInstanceStorage)))
        {
            return members;
        }

        if (!KeepInitializationOrder(
                isStatic: true,
                members: members,
                sorted: sorted)
            || !KeepInitializationOrder(
                isStatic: false,
                members: members,
                sorted: sorted))
        {
            return members;
        }

        return SyntaxFactory
            .List(
                sorted);
    }

    private static bool HasCrossReferencingInitializer(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        HashSet<string> siblingNames
            = new(
                members
                    .SelectMany(
                        MemberNames),
                StringComparer.Ordinal);

        return members
            .SelectMany(
                InitializersOf)
            .SelectMany(
                initializer =>
                    initializer
                        .DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>())
            .Any(
                identifier =>
                    siblingNames
                        .Contains(
                            identifier
                                .Identifier
                                .ValueText));
    }

    private static IEnumerable<string> MemberNames(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Select(
                        v =>
                            v
                                .Identifier
                                .ValueText),
            EventFieldDeclarationSyntax e =>
                e
                    .Declaration
                    .Variables
                    .Select(
                        v =>
                            v
                                .Identifier
                                .ValueText),
            EventDeclarationSyntax e => [
                e
                    .Identifier
                    .ValueText
            ],
            PropertyDeclarationSyntax property => [
                property
                    .Identifier
                    .ValueText
            ],
            MethodDeclarationSyntax method => [
                method
                    .Identifier
                    .ValueText
            ],
            BaseTypeDeclarationSyntax type => [
                type
                    .Identifier
                    .ValueText
            ],
            DelegateDeclarationSyntax @delegate => [
                @delegate
                    .Identifier
                    .ValueText
            ],
            _ => [],
        };

    // Constructors sub-sort by parameter count; every other group ignores arity.
    private static int ArityOf(
        MemberDeclarationSyntax member)
        => member is ConstructorDeclarationSyntax constructor
            ? constructor
                .ParameterList
                .Parameters
                .Count
            : 0;

    private static string NameKeyOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax f =>
                f
                    .Declaration
                    .Variables
                    .FirstOrDefault()
                    ?.Identifier
                    .ValueText
                ?? "",
            EventFieldDeclarationSyntax e =>
                e
                    .Declaration
                    .Variables
                    .FirstOrDefault()
                    ?.Identifier
                    .ValueText
                ?? "",
            EventDeclarationSyntax e =>
                e
                    .Identifier
                    .ValueText,
            PropertyDeclarationSyntax property =>
                property
                    .Identifier
                    .ValueText,
            MethodDeclarationSyntax method =>
                method
                    .Identifier
                    .ValueText,
            BaseTypeDeclarationSyntax type =>
                type
                    .Identifier
                    .ValueText,
            DelegateDeclarationSyntax @delegate =>
                @delegate
                    .Identifier
                    .ValueText,
            OperatorDeclarationSyntax @operator =>
                @operator
                    .OperatorToken
                    .ValueText,
            ConversionOperatorDeclarationSyntax conversion =>
                conversion
                    .Type
                    .ToString(),
            _ => "",
        };

    // The members that hold an instance's data, in its layout: instance fields, event
    // fields, and properties the compiler gives a backing field (auto-properties and those
    // that use `field`).
    private static bool IsInstanceStorage(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                !HasModifier(
                    SyntaxKind.StaticKeyword,
                    field.Modifiers)
                && !HasModifier(
                    SyntaxKind.ConstKeyword,
                    field.Modifiers),
            EventFieldDeclarationSyntax eventField => !HasModifier(
                SyntaxKind.StaticKeyword,
                eventField.Modifiers),
            PropertyDeclarationSyntax property =>
                !HasModifier(
                    SyntaxKind.StaticKeyword,
                    property.Modifiers)
                && !HasModifier(
                    SyntaxKind.AbstractKeyword,
                    property.Modifiers)
                && !HasModifier(
                    SyntaxKind.ExternKeyword,
                    property.Modifiers)
                && property
                    .AccessorList is { } accessors
                && (accessors
                    .Accessors
                    .All(
                        accessor =>
                            accessor
                                .Body is null
                            && accessor
                                .ExpressionBody is null)
                    || accessors
                        .DescendantNodes()
                        .OfType<FieldExpressionSyntax>()
                        .Any()),
            _ => false,
        };

    // Field, auto-property and event-field initializers run in the order written: the
    // static ones when the type is first used, the instance ones in each constructor. One
    // that may run code (a call, a constructor, a property, an operator) can see which of
    // the others have run, so it keeps its place among them; those between two such
    // initializers sort among themselves. `sorted` gets that order in the slots it gave
    // the initialized members. False when the order would put a member in another
    // member's group: the type is then left as written.
    private static bool KeepInitializationOrder(
        bool isStatic,
        SyntaxList<MemberDeclarationSyntax> members,
        List<MemberDeclarationSyntax> sorted)
    {
        var sequence
            = members
                .Where(member => IsInitializedAt(isStatic, member))
                .ToList();

        if (!sequence
            .Any(
                MayRunCode))
        {
            return true;
        }

        Dictionary<MemberDeclarationSyntax, int> segments
            = new();

        var segment
            = 0;

        foreach (var member in sequence)
        {
            if (MayRunCode(member))
            {
                segments[member]
                    = ++segment;

                segment++;
            }
            else
            {
                segments[member]
                    = segment;
            }
        }

        var slots
            = Enumerable
                .Range(
                    0,
                    sorted.Count)
                .Where(index => segments.ContainsKey(sorted[index]))
                .ToList();

        var ordered
            = slots
                .Select(index => sorted[index])
                .OrderBy(member => segments[member])
                .ToList();

        if (slots
            .Where(
                (slot, index) =>
                    GroupOf(sorted[slot]) != GroupOf(ordered[index]))
            .Any())
        {
            return false;
        }

        for (
            var index = 0;
            index < slots.Count;
            index++)
        {
            sorted[slots[index]]
                = ordered[index];
        }

        return true;
    }

    private static bool IsInitializedAt(
        bool isStatic,
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field
                when !HasModifier(SyntaxKind.ConstKeyword, field.Modifiers) =>
                    HasModifier(
                        SyntaxKind.StaticKeyword,
                        field.Modifiers)
                        == isStatic
                    && field
                        .Declaration
                        .Variables
                        .Any(variable => variable.Initializer is not null),
            EventFieldDeclarationSyntax eventField =>
                HasModifier(
                    SyntaxKind.StaticKeyword,
                    eventField.Modifiers)
                    == isStatic
                && eventField
                    .Declaration
                    .Variables
                    .Any(variable => variable.Initializer is not null),
            PropertyDeclarationSyntax property =>
                property
                    .Initializer is not null
                && HasModifier(
                    SyntaxKind.StaticKeyword,
                    property.Modifiers)
                    == isStatic,
            _ => false,
        };

    private static bool MayRunCode(
        MemberDeclarationSyntax member)
        => InitializersOf(
            member)
            .Concat(
                member is EventFieldDeclarationSyntax eventField
                    ? eventField
                        .Declaration
                        .Variables
                        .Where(variable => variable.Initializer is not null)
                        .Select(variable => variable.Initializer!.Value)
                    : [])
            .Any(initializer => !RunsNoCode(initializer));

    private static IEnumerable<ExpressionSyntax> InitializersOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Where(variable => variable.Initializer is not null)
                    .Select(variable => variable.Initializer!.Value),
            PropertyDeclarationSyntax
            {
                Initializer: not null
            } property => [
                property
                    .Initializer
                    .Value
            ],
            _ => [],
        };

    // Whether evaluating `expression` can run no code of its own: a literal, `default`,
    // `typeof`, `sizeof`, `nameof`, a lambda (making the delegate runs none of its body),
    // a constant read from a built-in type (`string.Empty`, `int.MaxValue`), and operators,
    // casts to built-in types and arrays over those. Anything else may: a call, a
    // constructor, a property, a user-defined operator, a read of another type's field
    // (which runs that type's static initializers).
    private static bool RunsNoCode(
        ExpressionSyntax expression)
        => expression switch
        {
            LiteralExpressionSyntax
                or DefaultExpressionSyntax
                or TypeOfExpressionSyntax
                or SizeOfExpressionSyntax
                or AnonymousFunctionExpressionSyntax => true,
            MemberAccessExpressionSyntax
            {
                Expression: PredefinedTypeSyntax
            } => true,
            InvocationExpressionSyntax
            {
                Expression: IdentifierNameSyntax
                {
                    Identifier.ValueText: "nameof"
                }
            } => true,
            ParenthesizedExpressionSyntax parenthesized => RunsNoCode(
                parenthesized.Expression),
            CheckedExpressionSyntax @checked => RunsNoCode(
                @checked.Expression),
            PostfixUnaryExpressionSyntax postfix when postfix
                .IsKind(
                    SyntaxKind.SuppressNullableWarningExpression) =>
                RunsNoCode(
                    postfix.Operand),
            PrefixUnaryExpressionSyntax prefix when prefix
                .Kind() is SyntaxKind.UnaryMinusExpression
                    or SyntaxKind.UnaryPlusExpression
                    or SyntaxKind.BitwiseNotExpression
                    or SyntaxKind.LogicalNotExpression =>
                RunsNoCode(
                    prefix.Operand),
            BinaryExpressionSyntax binary =>
                RunsNoCode(
                    binary.Left)
                && RunsNoCode(
                    binary.Right),
            ConditionalExpressionSyntax conditional =>
                RunsNoCode(
                    conditional.Condition)
                && RunsNoCode(
                    conditional.WhenTrue)
                && RunsNoCode(
                    conditional.WhenFalse),
            CastExpressionSyntax
            {
                Type: PredefinedTypeSyntax
            } cast => RunsNoCode(
                cast.Expression),
            ArrayCreationExpressionSyntax array =>
                array
                    .Type
                    .RankSpecifiers
                    .SelectMany(rank => rank.Sizes)
                    .All(
                        size =>
                            size is OmittedArraySizeExpressionSyntax
                            || RunsNoCode(
                                size))
                && (array
                    .Initializer is null
                    || array
                        .Initializer
                        .Expressions
                        .All(
                            RunsNoCode)),
            ImplicitArrayCreationExpressionSyntax array =>
                array
                    .Initializer
                    .Expressions
                    .All(
                        RunsNoCode),
            _ => false,
        };

    // The eight § 4.7 newspaper kind groups: constants, static fields, instance
    // fields, constructors, properties/indexers, events, methods, nested types.
    private static int GroupOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field
                when HasModifier(SyntaxKind.ConstKeyword, field.Modifiers) => 1,
            FieldDeclarationSyntax field
                when HasModifier(SyntaxKind.StaticKeyword, field.Modifiers) =>
                    2,
            FieldDeclarationSyntax => 3,
            ConstructorDeclarationSyntax => 4,
            PropertyDeclarationSyntax
                or IndexerDeclarationSyntax => 5,
            EventDeclarationSyntax
                or EventFieldDeclarationSyntax => 6,
            MethodDeclarationSyntax
                or DestructorDeclarationSyntax
                or OperatorDeclarationSyntax
                or ConversionOperatorDeclarationSyntax => 7,
            BaseTypeDeclarationSyntax
                or DelegateDeclarationSyntax => 8,
            _ => 9,
        };

    private static bool HasModifier(
        SyntaxKind modifier,
        SyntaxTokenList modifiers)
        => modifiers
            .Any(token => token.IsKind(modifier));
}
