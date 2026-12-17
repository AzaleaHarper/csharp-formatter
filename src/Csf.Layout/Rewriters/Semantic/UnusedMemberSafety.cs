using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Safety predicates for <see cref="UnusedPrivateMemberRewriter"/>: the gates that turn the
/// compiler's "unused" verdict into permission to remove a member (spec § 12).
/// </summary>
/// <remarks>
/// Every predicate is conservative: a false keep is a missed cleanup, a false remove deletes
/// live code.
/// </remarks>
internal static class UnusedMemberSafety
{
    // A serializer reflecting over a type carrying one of these may populate any member of it.
    private static readonly IReadOnlySet<string> TypeLevelSerializationMarkers
        = new HashSet<string>(
            System
                .StringComparer
                .Ordinal)
        {
            "DataContract",
            "JsonSerializable",
            "Serializable",
        };

    /// <summary>
    /// Returns true when every write to <paramref name="field"/> (assignment or <c>ref</c>/<c>out</c>
    /// argument) anywhere in the compilation lies in the field's declaring file.
    /// </summary>
    /// <remarks>
    /// A <c>CS0414</c> field is removed together with its assignments, and csf rewrites one file
    /// per pass and never edits a generated tree, so a write in any other file cannot be deleted
    /// with it. The initializer is necessarily in the declaring file, so only the other trees are
    /// scanned.
    /// </remarks>
    public static bool AllAssignmentsInDeclaringFile(
        IFieldSymbol field,
        SemanticModel model)
    {
        var declaringFilePath
            = DeclaringFilePath(
                field);

        bool TreeIsForeign(
            SyntaxTree syntaxTree)
            => !string
                .Equals(
                    syntaxTree
                        .FilePath,
                    declaringFilePath,
                    System
                        .StringComparison
                        .Ordinal);

        return !model
            .Compilation
            .SyntaxTrees
            .Where(
                TreeIsForeign)
            .Any(
                syntaxTree => TreeAssignsField(
                    model
                        .Compilation,
                    field,
                    syntaxTree));
    }

    // Empty when the field has no source declaration, which makes every tree foreign and so
    // keeps the field.
    private static string DeclaringFilePath(
        IFieldSymbol field)
        => field
            .DeclaringSyntaxReferences
            .Select(
                syntaxReference => syntaxReference
                    .SyntaxTree
                    .FilePath)
            .FirstOrDefault()
            ?? string.Empty;

    private static bool TreeAssignsField(
        Compilation compilation,
        IFieldSymbol field,
        SyntaxTree syntaxTree)
    {
        var semanticModel
            = compilation
                .GetSemanticModel(
                    syntaxTree);

        var descendants
            = syntaxTree
                .GetRoot()
                .DescendantNodes();

        bool AssignmentTargetsField(
            AssignmentExpressionSyntax assignment)
            => ExpressionBindsToField(
                assignment
                    .Left,
                field,
                semanticModel);

        bool RefOrOutArgumentTargetsField(
            ArgumentSyntax argument)
            => !argument
                .RefKindKeyword
                .IsKind(
                    SyntaxKind.None)
                && ExpressionBindsToField(
                    argument
                        .Expression,
                    field,
                    semanticModel);

        return descendants
            .OfType<AssignmentExpressionSyntax>()
            .Any(
                AssignmentTargetsField)
            || descendants
                .OfType<ArgumentSyntax>()
                .Any(
                    RefOrOutArgumentTargetsField);
    }

    private static bool ExpressionBindsToField(
        ExpressionSyntax expression,
        IFieldSymbol field,
        SemanticModel model)
        => model
            .GetSymbolInfo(
                expression)
            .Symbol is IFieldSymbol boundField
            && SymbolEqualityComparer
                .Default
                .Equals(
                    boundField
                        .OriginalDefinition,
                    field
                        .OriginalDefinition);

    // Any error means csf's best-effort compilation diverges from the real build, so its
    // unused-member verdict cannot be trusted.
    public static bool HasErrors(
        SemanticModel model)
        => model
            .GetDiagnostics()
            .Any(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    // csf compiles every project as a library, so GetEntryPoint returns null and the syntactic
    // `static Main` arm is the one that fires; CompilationUsageIndex has no per-tree model, hence
    // the optional parameter.
    public static bool IsProgramEntryPoint(
        IMethodSymbol methodSymbol,
        SemanticModel? model)
        => SemanticEntryPointMatch(
            methodSymbol,
            model)
            || IsStaticMain(
                methodSymbol);

    private static bool SemanticEntryPointMatch(
        IMethodSymbol methodSymbol,
        SemanticModel? model)
        => model is { } semanticModel
            && SymbolEqualityComparer
                .Default
                .Equals(
                    methodSymbol,
                    semanticModel
                        .Compilation
                        .GetEntryPoint(
                            default));

    /// <summary>
    /// Returns true when an attribute may mark <paramref name="member"/> as used invisibly
    /// (reflection, serialization, DI, tests).
    /// </summary>
    /// <remarks>
    /// Any attribute counts (spec § 12): a framework csf does not model could consume the
    /// member, and a presence check cannot be wrong by omission the way an allowlist can.
    /// </remarks>
    public static bool IsProtectedByAttribute(
        ISymbol member)
        => member.GetAttributes().Length > 0
            || ContainingTypeHasSerializationMarker(
                member);

    private static bool ContainingTypeHasSerializationMarker(
        ISymbol member)
        => member
            .ContainingType is { } containingType
            && containingType
                .GetAttributes()
                .Any(
                    attributeData => AttributeNameIn(
                        attributeData,
                        TypeLevelSerializationMarkers));

    // An attribute derived from a known one is not matched by name; IsProtectedByAttribute keeps
    // any attributed member anyway, so that case is covered.
    private static bool AttributeNameIn(
        AttributeData attributeData,
        IReadOnlySet<string> names)
    {
        var attributeName
            = attributeData
                .AttributeClass
                ?.Name;

        if (attributeName is null)
        {
            return false;
        }

        return names
            .Contains(
                attributeName)
            || names
                .Contains(
                    StripAttributeSuffix(
                        attributeName));
    }

    private static string StripAttributeSuffix(
        string attributeName)
        => attributeName
            .EndsWith(
                "Attribute",
                System
                    .StringComparison
                    .Ordinal)
            ? attributeName[..^"Attribute".Length]
            : attributeName;

    /// <summary>
    /// Returns true when <paramref name="member"/> is private and of a shape removal may touch
    /// (spec § 12 lists the exclusions).
    /// </summary>
    public static bool IsRemovableShape(
        ISymbol member,
        SemanticModel? model)
    {
        if (member.DeclaredAccessibility != Accessibility.Private)
        {
            return false;
        }

        // The usage index misses a simple-name call to an extension block's static member.
        if (member
                .ContainingType is
            {
                IsExtension: true
            })
        {
            return false;
        }

        if (member is not IMethodSymbol methodSymbol)
        {
            return true;
        }

        return MethodShapeIsRemovable(
            methodSymbol,
            model);
    }

    private static bool MethodShapeIsRemovable(
        IMethodSymbol methodSymbol,
        SemanticModel? model)
    {
        if (methodSymbol
                .MethodKind is MethodKind.Constructor
                    or MethodKind.StaticConstructor
                    or MethodKind.Destructor)
        {
            return false;
        }

        if (methodSymbol
                .MethodKind is MethodKind.UserDefinedOperator
                    or MethodKind.Conversion)
        {
            return false;
        }

        if (methodSymbol
            .IsExtern
            || IsAnyPartialMethodPart(
                methodSymbol)
            || IsExplicitInterfaceImplementation(
                methodSymbol))
        {
            return false;
        }

        return !IsProgramEntryPoint(
            methodSymbol,
            model);
    }

    // All three properties are needed to catch both parts in every pairing: the definition has
    // IsPartialDefinition, the implementation a PartialDefinitionPart, and a definition with an
    // implementation a PartialImplementationPart. Removing a split partial is a cross-file edit.
    private static bool IsAnyPartialMethodPart(
        IMethodSymbol methodSymbol)
        => methodSymbol
            .IsPartialDefinition
            || methodSymbol
                .PartialDefinitionPart is not null
            || methodSymbol
                .PartialImplementationPart is not null;

    // An explicit implementation reports DeclaredAccessibility.Private, yet a caller binds to
    // the interface member, so reachability never anchors it and removing it breaks the contract
    // (CS0535).
    private static bool IsExplicitInterfaceImplementation(
        IMethodSymbol methodSymbol)
        => methodSymbol
            .MethodKind
            == MethodKind.ExplicitInterfaceImplementation;

    /// <summary>
    /// Returns true only for an expression provably free of side effects, so that a dead
    /// field's assignment of it can be dropped without losing an observable effect.
    /// </summary>
    /// <remarks>
    /// A member access to a field is pure but one to a property or event is not, and the two
    /// share a syntactic shape, so the <see cref="SemanticModel"/> decides; an unresolved member
    /// is impure. The compiler does not raise <c>CS0414</c> when an assignment's right-hand side
    /// is an invocation or property read, so this gate matters for a field whose assignments mix
    /// a literal with a side-effecting value.
    /// </remarks>
    public static bool IsSideEffectFree(
        ExpressionSyntax expression,
        SemanticModel model)
        => expression switch
        {
            LiteralExpressionSyntax => true,
            DefaultExpressionSyntax => true,
            ThisExpressionSyntax => true,
            InvocationExpressionSyntax invocation => ExpressionShapes
                .IsNameOf(
                    invocation),
            IdentifierNameSyntax identifierName => IsPureSymbolReference(
                model,
                identifierName),
            MemberAccessExpressionSyntax memberAccess => MemberAccessIsSideEffectFree(
                memberAccess,
                model),
            BinaryExpressionSyntax binary => IsSideEffectFree(
                binary
                    .Left,
                model)
                && IsSideEffectFree(
                    binary
                        .Right,
                    model),
            PrefixUnaryExpressionSyntax prefixUnary => ExpressionShapes
                .IsPureUnaryOperator(
                    prefixUnary
                        .Kind())
                && IsSideEffectFree(
                    prefixUnary
                        .Operand,
                    model),
            ParenthesizedExpressionSyntax parenthesized => IsSideEffectFree(
                parenthesized
                    .Expression,
                model),
            CastExpressionSyntax cast => IsSideEffectFree(
                cast
                    .Expression,
                model),
            ConditionalExpressionSyntax conditional => IsSideEffectFree(
                conditional
                    .Condition,
                model)
                && IsSideEffectFree(
                    conditional
                        .WhenTrue,
                    model)
                && IsSideEffectFree(
                    conditional
                        .WhenFalse,
                    model),
            IsPatternExpressionSyntax isPattern => IsSideEffectFree(
                isPattern
                    .Expression,
                model),
            _ => false,
        };

    private static bool MemberAccessIsSideEffectFree(
        MemberAccessExpressionSyntax memberAccess,
        SemanticModel model)
        => IsSideEffectFree(
            memberAccess
                .Expression,
            model)
            && IsPureSymbolReference(
                model,
                memberAccess
                    .Name);

    private static bool IsPureSymbolReference(
        SemanticModel model,
        SimpleNameSyntax simpleName)
        => model
            .GetSymbolInfo(
                simpleName)
            .Symbol is { } symbol
            && SymbolReferenceIsSideEffectFree(
                symbol);

    // A non-invoked method group and a type or namespace name (the receiver of `Type.Field`)
    // run nothing; a property is left out because its getter may.
    private static bool SymbolReferenceIsSideEffectFree(
        ISymbol symbol)
        => symbol
            .Kind is SymbolKind.Field
                or SymbolKind.Local
                or SymbolKind.Parameter
                or SymbolKind.Method
                or SymbolKind.NamedType
                or SymbolKind.Namespace
                or SymbolKind.TypeParameter;

    internal static bool IsStaticMain(
        IMethodSymbol method)
        => method
            .IsStatic
            && method.Name == "Main";
}
