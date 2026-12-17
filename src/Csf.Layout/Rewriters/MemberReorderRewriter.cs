using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Sorts a type's members into the spec's kind groups, alphabetically within each, with
/// constructors by arity (spec § 7). The newspaper order of the methods group needs a
/// semantic model and follows in <see cref="Semantic.NewspaperOrderRewriter"/>.
/// </summary>
/// <remarks>
/// Initializers run in the order written, so members whose initializers may run code keep
/// their relative order, and a type is left as written when that order cannot be kept. Enum
/// members and a union's case types are positional and never sorted; an extension block
/// sorts as a nameless nested type.
/// </remarks>
public sealed class MemberReorderRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>
    /// Carries a method's index among its type's methods as written, so that the newspaper
    /// pass, which sees only the sorted methods group, can leave a method it cannot place where
    /// it was.
    /// </summary>
    internal const string WrittenMethodSlotKind
        = "csf.member-order.written-slot";

    /// <summary>
    /// Marks a member whose initializer <see cref="Semantic.InitializerProof"/> has shown to
    /// run no code. Syntax alone cannot see a value's type or its conversion to a type declared
    /// elsewhere, so it counts <c>null!</c> into a class or <c>typeof(...)</c> as code.
    /// </summary>
    internal static readonly SyntaxAnnotation ProvenToRunNoCode
        = new(
            "csf.member-order.runs-no-code");

    internal static bool MayRunCodeBySyntax(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => field
                .Declaration
                .Variables
                .Any(
                    variable => variable
                        .Initializer is { } initializer
                        && !InitializesWithoutCode(
                            field
                                .Declaration
                                .Type,
                            initializer
                                .Value)),
            PropertyDeclarationSyntax
            {
                Initializer: { } initializer
            } property => !InitializesWithoutCode(
                property
                    .Type,
                initializer
                    .Value),
            // An event's type is a delegate, and a delegate declares no conversions.
            EventFieldDeclarationSyntax eventField => eventField
                .Declaration
                .Variables
                .Any(
                    variable => variable
                        .Initializer is { } initializer
                        && !RunsNoCode(
                            initializer
                                .Value)),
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

    // Making a delegate runs none of the lambda's body; a read of another type's field runs
    // that type's static initializers; `default` of a non-built-in type runs nothing itself,
    // but an operator or conversion of its value can.
    private static bool RunsNoCode(
        ExpressionSyntax expression)
        => expression switch
        {
            DefaultExpressionSyntax @default => IsBuiltIn(
                @default
                    .Type),
            LiteralExpressionSyntax
                or TypeOfExpressionSyntax
                or SizeOfExpressionSyntax
                or AnonymousFunctionExpressionSyntax => true,
            MemberAccessExpressionSyntax
            {
                Expression: PredefinedTypeSyntax
            } => true,
            InvocationExpressionSyntax invocation
                when ExpressionShapes
                    .IsNameOf(
                        invocation)
                => true,
            ParenthesizedExpressionSyntax parenthesized => RunsNoCode(
                parenthesized
                    .Expression),
            CheckedExpressionSyntax @checked => RunsNoCode(
                @checked
                    .Expression),
            PostfixUnaryExpressionSyntax postfix
                when postfix
                    .IsKind(
                        SyntaxKind.SuppressNullableWarningExpression)
                => RunsNoCode(
                    postfix
                        .Operand),
            PrefixUnaryExpressionSyntax prefix
                when ExpressionShapes
                    .IsPureUnaryOperator(
                        prefix
                            .Kind())
                => RunsNoCode(
                    prefix
                        .Operand),
            BinaryExpressionSyntax binary => RunsNoCode(
                binary
                    .Left)
                && RunsNoCode(
                    binary
                        .Right),
            ConditionalExpressionSyntax conditional => RunsNoCode(
                conditional
                    .Condition)
                && RunsNoCode(
                    conditional
                        .WhenTrue)
                && RunsNoCode(
                    conditional
                        .WhenFalse),
            CastExpressionSyntax
            {
                Type: PredefinedTypeSyntax
            } cast => RunsNoCode(
                cast
                    .Expression),
            ArrayCreationExpressionSyntax array => array
                .Type
                .RankSpecifiers
                .SelectMany(
                    rank => rank
                        .Sizes)
                .All(
                    size => size is OmittedArraySizeExpressionSyntax
                        || RunsNoCode(
                            size))
                && (array
                    .Initializer is null
                    || array
                        .Initializer
                        .Expressions
                        .All(
                            element => InitializesWithoutCode(
                                array
                                    .Type
                                    .ElementType,
                                element))),
            ImplicitArrayCreationExpressionSyntax array => array
                .Initializer
                .Expressions
                .All(
                    RunsNoCode),
            _ => false,
        };

    // A value that runs no code has a built-in type, `Type`, an array type or none, and
    // none of those declares a conversion; but the target type can (a number or `null` into
    // a struct). No conversion runs for `default`, already of the type, for a lambda, which
    // only becomes a delegate, or for `null` into a nullable or array type.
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
            SyntaxKind.NullLiteralExpression => type is NullableTypeSyntax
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
                parenthesized
                    .Expression),
            PostfixUnaryExpressionSyntax postfix
                when postfix
                    .IsKind(
                        SyntaxKind.SuppressNullableWarningExpression)
                => Unwrapped(
                    postfix
                        .Operand),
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
                nullable
                    .ElementType),
            ArrayTypeSyntax array => IsBuiltIn(
                array
                    .ElementType),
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
                    node
                        .Members,
                    KeepsLayout(
                        node
                            .AttributeLists,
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
                    node
                        .Members));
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
                    node
                        .Members));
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
                    node
                        .Members,
                    KeepsLayout(
                        node
                            .AttributeLists,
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
                    node
                        .Members,
                    KeepsLayout(
                        node
                            .AttributeLists,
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
                .SelectMany(
                    list => list
                        .Attributes)
                .Where(
                    attribute => LastName(
                        attribute
                            .Name) is "StructLayout"
                                or "StructLayoutAttribute")
                .Select(
                    attribute => attribute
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
            .All(
                kind => kind is "Auto"
                    or "Explicit");
    }

    // Null for anything but a name or a member access.
    private static string? LastName(
        ExpressionSyntax expression)
        => expression switch
        {
            QualifiedNameSyntax qualified => qualified
                .Right
                .Identifier
                .ValueText,
            AliasQualifiedNameSyntax aliasQualified => aliasQualified
                .Name
                .Identifier
                .ValueText,
            SimpleNameSyntax simple => simple
                .Identifier
                .ValueText,
            MemberAccessExpressionSyntax memberAccess => memberAccess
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
                    node
                        .Members,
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

        if (HasCrossReferencingInitializer(
            members))
        {
            return members;
        }

        if (PreprocessorTrivia
            .AnyMemberCarriesDirective(
                members))
        {
            // A directive pair lives in the trivia of the members it brackets; reordering
            // would separate it.
            return members;
        }

        // OrderBy is stable, so members tying on group/arity/name keep source order.
        var sorted
            = WithWrittenMethodSlots(
                members)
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
                initializer => initializer
                    .DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>())
            .Any(
                identifier => siblingNames
                    .Contains(
                        identifier
                            .Identifier
                            .ValueText));
    }

    private static IEnumerable<string> MemberNames(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => field
                .Declaration
                .Variables
                .Select(
                    v => v
                        .Identifier
                        .ValueText),
            EventFieldDeclarationSyntax e => e
                .Declaration
                .Variables
                .Select(
                    v => v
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
            FieldDeclarationSyntax field => field
                .Declaration
                .Variables
                .Where(
                    variable => variable
                        .Initializer is not null)
                .Select(
                    variable => variable
                        .Initializer!
                        .Value),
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

    private static IEnumerable<MemberDeclarationSyntax> WithWrittenMethodSlots(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        var slot
            = 0;

        foreach (MemberDeclarationSyntax member in members)
        {
            if (member is not MethodDeclarationSyntax method)
            {
                yield return member;

                continue;
            }

            yield return method
                .WithoutAnnotations(
                    WrittenMethodSlotKind)
                .WithAdditionalAnnotations(
                    new SyntaxAnnotation(
                        WrittenMethodSlotKind,
                        slot
                            .ToString(
                                System
                                    .Globalization
                                    .CultureInfo
                                    .InvariantCulture)));

            slot++;
        }
    }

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
            FieldDeclarationSyntax f => f
                .Declaration
                .Variables
                .FirstOrDefault()
                ?.Identifier
                .ValueText
                ?? "",
            EventFieldDeclarationSyntax e => e
                .Declaration
                .Variables
                .FirstOrDefault()
                ?.Identifier
                .ValueText
                ?? "",
            EventDeclarationSyntax e => e
                .Identifier
                .ValueText,
            PropertyDeclarationSyntax property => property
                .Identifier
                .ValueText,
            MethodDeclarationSyntax method => method
                .Identifier
                .ValueText,
            BaseTypeDeclarationSyntax type => type
                .Identifier
                .ValueText,
            DelegateDeclarationSyntax @delegate => @delegate
                .Identifier
                .ValueText,
            OperatorDeclarationSyntax @operator => @operator
                .OperatorToken
                .ValueText,
            ConversionOperatorDeclarationSyntax conversion => conversion
                .Type
                .ToString(),
            _ => "",
        };

    // A property the compiler gives a backing field holds data too, so it is part of the
    // layout.
    private static bool IsInstanceStorage(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field => !field
                .Modifiers
                .Any(
                    SyntaxKind.StaticKeyword)
                && !field
                    .Modifiers
                    .Any(
                        SyntaxKind.ConstKeyword),
            EventFieldDeclarationSyntax eventField => !eventField
                .Modifiers
                .Any(
                    SyntaxKind.StaticKeyword),
            PropertyDeclarationSyntax property => !property
                .Modifiers
                .Any(
                    SyntaxKind.StaticKeyword)
                && HasCompilerBackingField(
                    property),
            _ => false,
        };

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
                    accessor => accessor
                        .Body is null
                        && accessor
                            .ExpressionBody is null)
                == true
                || property
                    .DescendantNodes()
                    .OfType<FieldExpressionSyntax>()
                    .Any());

    // Initializers run in the order written, and one that may run code can see which of
    // the others have run, so it keeps its place among them; those between two such
    // initializers sort among themselves. False when keeping that order would put a member
    // in another group, and the type is then left as written.
    private static bool KeepInitializationOrder(
        bool isStatic,
        SyntaxList<MemberDeclarationSyntax> members,
        List<MemberDeclarationSyntax> sorted)
    {
        var sequence
            = members
                .Where(
                    member => IsInitializedAt(
                        isStatic,
                        member))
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
            if (MayRunCode(
                member))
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
                    sorted
                        .Count)
                .Where(
                    index => segments
                        .ContainsKey(
                            sorted[index]))
                .ToList();

        var ordered
            = slots
                .Select(
                    index => sorted[index])
                .OrderBy(
                    member => segments[member])
                .ToList();

        if (slots
            .Where(
                (slot, index) => GroupOf(
                    sorted[slot])
                    != GroupOf(
                        ordered[index]))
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
                when !field
                    .Modifiers
                    .Any(
                        SyntaxKind.ConstKeyword)
                => field.Modifiers.Any(SyntaxKind.StaticKeyword) == isStatic
                    && field
                        .Declaration
                        .Variables
                        .Any(
                            variable => variable
                                .Initializer is not null),
            EventFieldDeclarationSyntax eventField => eventField
                .Modifiers
                .Any(
                    SyntaxKind.StaticKeyword)
                == isStatic
                && eventField
                    .Declaration
                    .Variables
                    .Any(
                        variable => variable
                            .Initializer is not null),
            PropertyDeclarationSyntax property => property
                .Initializer is not null
                && property.Modifiers.Any(SyntaxKind.StaticKeyword) == isStatic,
            _ => false,
        };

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
                when field
                    .Modifiers
                    .Any(
                        SyntaxKind.ConstKeyword)
                => MemberGroup.Constants,
            FieldDeclarationSyntax field
                when field
                    .Modifiers
                    .Any(
                        SyntaxKind.StaticKeyword)
                => MemberGroup.StaticFields,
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

    // Two members may trade places only within one group.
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
