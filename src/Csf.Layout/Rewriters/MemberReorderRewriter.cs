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
    /// <summary>
    /// Marks a field, property or event field whose initializers the compiled code shows
    /// run no code (<see cref="Semantic.InitializerProof"/>). The test from the syntax
    /// alone cannot see a value's type, nor its conversion to a type declared elsewhere,
    /// so it counts <c>null!</c> into a class or <c>typeof(...)</c> into <c>Type</c> as
    /// code. A member carrying this mark is taken to run none.
    /// </summary>
    internal static readonly SyntaxAnnotation ProvenToRunNoCode
        = new(
            "csf.member-order.runs-no-code");

    // Whether a member's initializer may run code, from its syntax alone.
    internal static bool MayRunCodeBySyntax(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Any(
                        variable =>
                            variable
                                .Initializer is { } initializer
                            && !InitializesWithoutCode(
                                field
                                    .Declaration
                                    .Type,
                                initializer.Value)),
            PropertyDeclarationSyntax
            {
                Initializer: { } initializer
            } property => !InitializesWithoutCode(
                property.Type,
                initializer.Value),
            // An event's type is a delegate, and a delegate declares no conversions.
            EventFieldDeclarationSyntax eventField =>
                eventField
                    .Declaration
                    .Variables
                    .Any(
                        variable =>
                            variable
                                .Initializer is { } initializer
                            && !RunsNoCode(
                                initializer.Value)),
            _ => false,
        };

    private static bool InitializesWithoutCode(
        TypeSyntax type,
        ExpressionSyntax value)
        => RunsNoCode(
            value)
            && ConvertsWithoutCode(
                type,
                value);

    // Whether evaluating `expression` can run no code of its own: a literal, `default` of a
    // built-in type, `typeof`, `sizeof`, `nameof`, a lambda (making the delegate runs none of
    // its body), a constant read from a built-in type (`string.Empty`, `int.MaxValue`), and
    // operators, casts to built-in types and arrays over those. Anything else may: a call,
    // a constructor, a property, a user-defined operator or conversion, a read of another
    // type's field (which runs that type's static initializers). `default` of any other
    // type runs nothing itself, but an operator or a conversion of its value can.
    private static bool RunsNoCode(
        ExpressionSyntax expression)
        => expression switch
        {
            DefaultExpressionSyntax @default => IsBuiltIn(
                @default.Type),
            LiteralExpressionSyntax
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
                            element =>
                                InitializesWithoutCode(
                                    array
                                        .Type
                                        .ElementType,
                                    element))),
            ImplicitArrayCreationExpressionSyntax array =>
                array
                    .Initializer
                    .Expressions
                    .All(
                        RunsNoCode),
            _ => false,
        };

    // Whether converting `value`, which runs no code, to `type` calls no user-defined
    // conversion. Such a value has a built-in type, `Type` or an array type, or none (`null`,
    // `default`, a lambda), and none of those types declares a conversion; but `type` can:
    // from a number, a string or `null` to a struct, say. None can run when `type` is built
    // in, for `default`, which is already of `type`, for a lambda, which C# converts only to
    // a delegate, or for `null` to a nullable or an array type, which takes it as it is.
    private static bool ConvertsWithoutCode(
        TypeSyntax type,
        ExpressionSyntax value)
        => Unwrapped(
            value)
            .Kind() switch
        {
            SyntaxKind.DefaultLiteralExpression
                or SyntaxKind.SimpleLambdaExpression
                or SyntaxKind.ParenthesizedLambdaExpression
                or SyntaxKind.AnonymousMethodExpression => true,
            SyntaxKind.NullLiteralExpression =>
                type is NullableTypeSyntax
                    or ArrayTypeSyntax
                || IsBuiltIn(
                    type),
            _ => IsBuiltIn(
                type),
        };

    // `value` without the parentheses and `!` around it, which change neither what it runs
    // nor how it converts.
    private static ExpressionSyntax Unwrapped(
        ExpressionSyntax value)
        => value switch
        {
            ParenthesizedExpressionSyntax parenthesized => Unwrapped(
                parenthesized.Expression),
            PostfixUnaryExpressionSyntax postfix when postfix
                .IsKind(
                    SyntaxKind.SuppressNullableWarningExpression) =>
                Unwrapped(
                    postfix.Operand),
            _ => value,
        };

    // A built-in type, or a nullable or an array of one: every conversion to it from a value
    // that runs no code is the language's own.
    private static bool IsBuiltIn(
        TypeSyntax type)
        => type switch
        {
            PredefinedTypeSyntax => true,
            NullableTypeSyntax nullable => IsBuiltIn(
                nullable.ElementType),
            ArrayTypeSyntax array => IsBuiltIn(
                array.ElementType),
            _ => false,
        };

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
                        LastName(
                            attribute.Name) is "StructLayout"
                                or "StructLayoutAttribute")
                .Select(
                    attribute =>
                        attribute
                            .ArgumentList
                            ?.Arguments
                            .FirstOrDefault()
                            ?.Expression is { } kind
                            ? LastName(
                                kind)
                            : null)
                .ToList();

        if (layoutKinds.Count == 0)
        {
            return isValueType;
        }

        return !layoutKinds
            .All(kind => kind is "Auto" or "Explicit");
    }

    // The last identifier of a name or a member access, as the compiler reads it: `LayoutKind`
    // in `System.Runtime.InteropServices.LayoutKind`, whatever trivia sits between the parts.
    // Null for any other expression.
    private static string? LastName(
        ExpressionSyntax expression)
        => expression switch
        {
            QualifiedNameSyntax qualified =>
                qualified
                    .Right
                    .Identifier
                    .ValueText,
            AliasQualifiedNameSyntax aliasQualified =>
                aliasQualified
                    .Name
                    .Identifier
                    .ValueText,
            SimpleNameSyntax simple =>
                simple
                    .Identifier
                    .ValueText,
            MemberAccessExpressionSyntax memberAccess =>
                memberAccess
                    .Name
                    .Identifier
                    .ValueText,
            _ => null,
        };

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
    // that use `field`, in an accessor or in an `=>` body).
    private static bool IsInstanceStorage(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                !field
                    .Modifiers
                    .Any(
                        SyntaxKind.StaticKeyword)
                && !field
                    .Modifiers
                    .Any(
                        SyntaxKind.ConstKeyword),
            EventFieldDeclarationSyntax eventField =>
                !eventField
                    .Modifiers
                    .Any(
                        SyntaxKind.StaticKeyword),
            PropertyDeclarationSyntax property =>
                !property
                    .Modifiers
                    .Any(
                        SyntaxKind.StaticKeyword)
                && HasCompilerBackingField(
                    property),
            _ => false,
        };

    // A property the compiler gives a backing field: neither abstract nor extern, and either
    // every accessor has no body (an auto-property) or the property speaks of `field`, in an
    // accessor or in an `=>` body.
    private static bool HasCompilerBackingField(
        PropertyDeclarationSyntax property)
        => !property
            .Modifiers
            .Any(
                SyntaxKind.AbstractKeyword)
            && !property
                .Modifiers
                .Any(
                    SyntaxKind.ExternKeyword)
            && (property
                .AccessorList
                ?.Accessors
                .All(
                    accessor =>
                        accessor
                            .Body is null
                        && accessor
                            .ExpressionBody is null)
                == true
                || property
                    .DescendantNodes()
                    .OfType<FieldExpressionSyntax>()
                    .Any());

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
                when !field.Modifiers.Any(SyntaxKind.ConstKeyword) =>
                    field.Modifiers.Any(SyntaxKind.StaticKeyword) == isStatic
                    && field
                        .Declaration
                        .Variables
                        .Any(variable => variable.Initializer is not null),
            EventFieldDeclarationSyntax eventField =>
                eventField.Modifiers.Any(SyntaxKind.StaticKeyword) == isStatic
                && eventField
                    .Declaration
                    .Variables
                    .Any(variable => variable.Initializer is not null),
            PropertyDeclarationSyntax property =>
                property
                    .Initializer is not null
                && property.Modifiers.Any(SyntaxKind.StaticKeyword) == isStatic,
            _ => false,
        };

    // Whether a member's initializer may run code: in what it evaluates, or in converting
    // its value to the member's type. A member marked as proven to run none does not.
    private static bool MayRunCode(
        MemberDeclarationSyntax member)
        => !member
            .HasAnnotation(
                ProvenToRunNoCode)
            && MayRunCodeBySyntax(
                member);

    private static MemberGroup GroupOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field
                when field.Modifiers.Any(SyntaxKind.ConstKeyword) =>
                    MemberGroup.Constants,
            FieldDeclarationSyntax field
                when field.Modifiers.Any(SyntaxKind.StaticKeyword) =>
                    MemberGroup.StaticFields,
            FieldDeclarationSyntax => MemberGroup.InstanceFields,
            ConstructorDeclarationSyntax => MemberGroup.Constructors,
            PropertyDeclarationSyntax
                or IndexerDeclarationSyntax => MemberGroup.Properties,
            EventDeclarationSyntax
                or EventFieldDeclarationSyntax => MemberGroup.Events,
            MethodDeclarationSyntax
                or DestructorDeclarationSyntax
                or OperatorDeclarationSyntax
                or ConversionOperatorDeclarationSyntax => MemberGroup.Methods,
            BaseTypeDeclarationSyntax
                or DelegateDeclarationSyntax => MemberGroup.NestedTypes,
            _ => MemberGroup.Other,
        };

    /// <summary>
    /// The eight § 4.7 newspaper kind groups, in their order, and a ninth for whatever else
    /// a type holds. Two members may trade places only within one group.
    /// </summary>
    private enum MemberGroup
    {
        Constants = 1,
        StaticFields = 2,
        InstanceFields = 3,
        Constructors = 4,
        Properties = 5,
        Events = 6,
        Methods = 7,
        NestedTypes = 8,
        Other = 9,
    }
}
