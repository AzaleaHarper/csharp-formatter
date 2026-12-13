using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The pure safety-floor predicates for <see cref="UnusedPrivateMemberRewriter"/> — the
/// gates that convert "the compiler flagged this member unused" into "it is SAFE to remove
/// it". Extracted from the rewriter so each gate is a small, independently-tested function
/// over an <see cref="ISymbol"/> / <see cref="SemanticModel"/> (no syntax-rewrite state).
/// </summary>
/// <remarks>
/// Every predicate is CONSERVATIVE: when in doubt, KEEP the member. A false keep is a
/// missed cleanup (harmless); a false remove deletes live code
/// (<see cref="incomplete-compilation-dont-trust-absent-usage">positive proof only</see>).
/// </remarks>
internal static class UnusedMemberSafety
{
    // Type-level serialization markers: a member of a type carrying one may be populated by
    // a serializer reflecting over the whole type, so every member of such a type is KEPT.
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
    /// CROSS-FILE write-location gate for the <c>CS0414</c> safe subset. A field assigned but
    /// never read can be removed only if csf can delete EVERY write to it — and csf rewrites one
    /// file per pass and never edits generated / read-only trees, so a write living in any tree
    /// OTHER than the field's declaring file is UNREWRITABLE. Returns <c>true</c> only when every
    /// write — a simple or compound <c>AssignmentExpression</c>, or a <c>ref</c>/<c>out</c>
    /// argument — across the WHOLE compilation lives in the declaring file; <c>false</c> if any
    /// write is in a sibling hand-written partial or a #150 generated partial.
    /// </summary>
    /// <remarks>
    /// The field's initializer is necessarily in the declaring file (a field is declared exactly
    /// once), so only ASSIGNMENT-class writes in OTHER trees can disqualify it — this scans the
    /// non-declaring trees and short-circuits on the first foreign write. (Reads are irrelevant:
    /// <c>CS0414</c> already proves the value is never read; this gate locates the WRITES.)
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
                    syntaxTree.FilePath,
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
                syntaxTree =>
                    TreeAssignsField(
                        model.Compilation,
                        field,
                        syntaxTree));
    }

    // The path of the file declaring the field — a field is declared exactly once, so a single
    // DeclaringSyntaxReference exists. Empty string when (defensively) the field has no source
    // declaration, which makes every real tree "foreign" and so KEEPS the field.
    private static string DeclaringFilePath(
        IFieldSymbol field)
        => field
            .DeclaringSyntaxReferences
            .Select(
                syntaxReference =>
                    syntaxReference
                        .SyntaxTree
                        .FilePath)
            .FirstOrDefault()
            ?? string.Empty;

    // True when any node in the tree WRITES the field: a simple/compound assignment whose target
    // is the field, or a ref/out argument naming the field. Resolves each candidate via the
    // tree's own model and compares against the field's original definition.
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
            => ExpressionBindsToField(assignment.Left, field, semanticModel);

        bool RefOrOutArgumentTargetsField(
            ArgumentSyntax argument)
            => !argument
                .RefKindKeyword
                .IsKind(
                    SyntaxKind.None)
                && ExpressionBindsToField(
                    argument.Expression,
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
                    boundField.OriginalDefinition,
                    field.OriginalDefinition);

    // GUARD (positive-proof floor): trust the compiler's unused-field verdict ONLY when the
    // file otherwise binds with NO error of any kind — any error means csf's best-effort
    // per-project compilation diverges from the real build, so its CS0169 cannot be trusted.
    // Copied verbatim from UnusedUsingRewriter.HasErrors (the shared floor discipline).
    public static bool HasErrors(
        SemanticModel model)
        => model
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    // The C# program entry point — copied from MemberRenameRewriter.IsProgramEntryPoint. The
    // syntactic `static Main` arm is the ACTIVE guard (csf's loader compiles as a library, so
    // GetEntryPoint returns null); the semantic arm is forward-looking defense. The model is
    // OPTIONAL: CompilationUsageIndex classifies a method's shape with no per-tree model (it
    // reasons over symbols across every tree), so when it is null only the syntactic arm runs —
    // exactly the arm that is active in csf's library compilation anyway.
    public static bool IsProgramEntryPoint(
        IMethodSymbol methodSymbol,
        SemanticModel? model)
        => SemanticEntryPointMatch(
            methodSymbol,
            model)
            || methodSymbol.IsStatic && methodSymbol.Name == "Main";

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
    /// Conservative attribute guard. The spec's allowlist (<c>[JsonInclude]</c>,
    /// <c>[DataMember]</c>, <c>[Fact]</c>, …) is the set of KNOWN reflection / serialization
    /// / DI / test attributes that mark a member as used invisibly — but the spec also keeps
    /// a member bearing ANY unknown/custom attribute (a framework csf does not model could
    /// consume it). Those two clauses together mean "any attribute on the member → KEEP", so
    /// this collapses to a presence check — strictly more conservative than enumerating the
    /// allowlist, and no allowlist can be wrong by omission. A member is ALSO kept when its
    /// containing type carries a type-level serialization marker (<c>[Serializable]</c> /
    /// <c>[DataContract]</c> / <c>[JsonSerializable]</c>), where a serializer reflecting over
    /// the whole type may populate any member.
    /// </summary>
    public static bool IsProtectedByAttribute(
        ISymbol member)
        => member.GetAttributes().Length > 0
            || ContainingTypeHasSerializationMarker(
                member);

    // True when the member's containing type carries a type-level serialization marker
    // ([Serializable] / [DataContract] / [JsonSerializable]) — a serializer reflecting over
    // the type may populate any member, so the member is kept.
    private static bool ContainingTypeHasSerializationMarker(
        ISymbol member)
        => member
            .ContainingType is { } containingType
            && containingType
                .GetAttributes()
                .Any(
                    attributeData =>
                        AttributeNameIn(
                            attributeData,
                            TypeLevelSerializationMarkers));

    // Whether the attribute's class simple name (with or without the "Attribute" suffix) is
    // in <paramref name="names"/>. A custom attribute that derives from a known one is NOT
    // matched by name here — but IsProtectedByAttribute keeps ANY attributed member anyway,
    // so the unknown-derived case is covered by the broader guard.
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
    /// Structural exclusions: a member is a removable SHAPE only when it is <c>private</c>
    /// and not one of the structurally-special members removal must never touch — a
    /// constructor, EITHER part of a partial method, an explicit interface implementation, an
    /// <c>extern</c>/<c>[DllImport]</c> method, an operator/conversion, the program entry
    /// point, or any member of an extension block.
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
            // Fields (and other future non-method members) clear the method-only exclusions.
            return true;
        }

        return MethodShapeIsRemovable(
            methodSymbol,
            model);
    }

    // The method-only structural exclusions (constructors, BOTH parts of a partial method,
    // explicit interface implementations, extern/DllImport, operators/conversions, entry point).
    // Fields never reach here.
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
            || IsAnyPartialMethodPart(methodSymbol)
            || IsExplicitInterfaceImplementation(methodSymbol))
        {
            return false;
        }

        return !IsProgramEntryPoint(
            methodSymbol,
            model);
    }

    // True when the method is EITHER part of a partial method. The definition has
    // IsPartialDefinition; the impl has a PartialDefinitionPart; a def that has an impl has a
    // PartialImplementationPart — checking all three catches both parts in every pairing (the
    // IsPartialDefinition-only check missed the impl). Removing a split partial is a cross-file
    // edit csf does not do, so neither part is removable.
    private static bool IsAnyPartialMethodPart(
        IMethodSymbol methodSymbol)
        => methodSymbol
            .IsPartialDefinition
            || methodSymbol
                .PartialDefinitionPart is not null
            || methodSymbol
                .PartialImplementationPart is not null;

    // True for an explicit interface implementation (`void IFoo.M(){}`). It reports
    // DeclaredAccessibility==Private, so it would otherwise pass the private gate — but a caller
    // binds to the INTERFACE member, never this concrete impl, so reachability never anchors it and
    // removing it breaks the interface contract (CS0535). Mirrors the special-casing in
    // ExplicitAccessRewriter / NewspaperOrderRewriter / ReorderPlanner.
    private static bool IsExplicitInterfaceImplementation(
        IMethodSymbol methodSymbol)
        => methodSymbol
            .MethodKind
            == MethodKind.ExplicitInterfaceImplementation;

    /// <summary>
    /// CONSERVATIVE purity classifier for a <c>CS0414</c> assignment's right-hand side. When a
    /// dead-but-assigned field is removed, every assignment to it goes too — so evaluating that
    /// RHS must be droppable WITHOUT changing observable behaviour. Returns <c>true</c> only for
    /// expressions PROVABLY free of side effects (a closed whitelist): a literal, <c>default</c>
    /// / <c>default(T)</c>, <c>nameof(…)</c>, <c>this</c>, a reference to a field / local /
    /// parameter / constant (a bare read of a storage location, no getter to run), and the
    /// arithmetic / string-concat / comparison / logical / unary-<c>!</c>/<c>-</c>/<c>+</c>/<c>~</c>
    /// / parenthesized / cast / conditional / pattern compositions OVER pure operands. Everything
    /// else — any invocation, object creation, <c>await</c>, a member access binding to a PROPERTY
    /// (the getter may have side effects) or an EVENT, element access / indexer, <c>++</c>/<c>--</c>,
    /// an assignment, <c>ref</c>/<c>out</c>, <c>stackalloc</c>, a lambda, a collection/array
    /// creation, or an UNKNOWN node kind — is treated as side-effecting (<c>false</c>).
    /// </summary>
    /// <remarks>
    /// A <see cref="MemberAccessExpressionSyntax"/> to a FIELD is pure; to a PROPERTY or EVENT it
    /// is not — the same syntactic shape, distinguished only by the bound <see cref="ISymbol"/>,
    /// so the <see cref="SemanticModel"/> is consulted (an unresolved member → impure, KEEP). In
    /// PRACTICE the compiler does not even raise <c>CS0414</c> when any assignment's RHS is an
    /// invocation / property read (it counts the field as "used"), so this predicate is mostly
    /// belt-and-braces — but it is the gate that correctly KEEPS a field whose multiple
    /// assignments mix a trivial literal (which DOES raise <c>CS0414</c>) with a side-effecting
    /// one the caller must still honour.
    /// </remarks>
    public static bool IsSideEffectFree(
        ExpressionSyntax expression,
        SemanticModel model)
        => expression switch
        {
            // Leaf pure forms: literals, default, nameof, this.
            LiteralExpressionSyntax => true,
            DefaultExpressionSyntax => true,
            ThisExpressionSyntax => true,
            InvocationExpressionSyntax invocation => IsNameOf(
                invocation),
            // A bare identifier is pure only when it resolves to a STORAGE read (field / local /
            // parameter / const) — never a property (a getter) or an unresolved name.
            IdentifierNameSyntax identifierName => IsPureSymbolReference(
                model,
                identifierName),
            // A member access (`a.b`) is pure only when its bound member is a storage read; a
            // property or event (or unresolved) is impure. The receiver must also be pure.
            MemberAccessExpressionSyntax memberAccess =>
                MemberAccessIsSideEffectFree(
                    memberAccess,
                    model),
            // Compositions: pure iff EVERY operand is pure (recurse).
            BinaryExpressionSyntax binary =>
                IsSideEffectFree(
                    binary.Left,
                    model)
                && IsSideEffectFree(
                    binary.Right,
                    model),
            PrefixUnaryExpressionSyntax prefixUnary =>
                IsPureUnaryOperator(
                    prefixUnary)
                && IsSideEffectFree(
                    prefixUnary.Operand,
                    model),
            ParenthesizedExpressionSyntax parenthesized => IsSideEffectFree(
                parenthesized.Expression,
                model),
            CastExpressionSyntax cast => IsSideEffectFree(
                cast.Expression,
                model),
            ConditionalExpressionSyntax conditional =>
                IsSideEffectFree(
                    conditional.Condition,
                    model)
                && IsSideEffectFree(
                    conditional.WhenTrue,
                    model)
                && IsSideEffectFree(
                    conditional.WhenFalse,
                    model),
            IsPatternExpressionSyntax isPattern => IsSideEffectFree(
                isPattern.Expression,
                model),
            // Anything not on the whitelist — invocation, object creation, await, indexer,
            // ++/--, assignment, lambda, collection/array creation, … — is conservatively impure.
            _ => false,
        };

    // A `nameof(x)` is a compile-time constant string — pure — even though it parses as an
    // InvocationExpression. Its callee is the contextual `nameof` keyword surfaced as an
    // IdentifierName, never a bound method, so a real call is distinguished from it here.
    private static bool IsNameOf(
        InvocationExpressionSyntax invocation)
        => invocation
            .Expression is IdentifierNameSyntax
        {
            Identifier.ValueText: "nameof"
        };

    // True when the simple name resolves (via the model) to a side-effect-free READ: a field, a
    // local, a parameter, a constant, OR a non-invoked method group (referencing a method runs
    // nothing). A PROPERTY is impure (the getter may have side effects); an unresolved symbol is
    // impure (positive-proof floor — never trust an absent binding). A type/namespace reference
    // (e.g. the receiver of `Type.Field`) is a pure compile-time name.
    private static bool IsPureSymbolReference(
        SemanticModel model,
        SimpleNameSyntax simpleName)
        => model
            .GetSymbolInfo(
                simpleName)
            .Symbol is { } symbol
            && SymbolReferenceIsSideEffectFree(
                symbol);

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

    // A member access `receiver.Name` is pure only when the receiver is itself pure AND the bound
    // member is a side-effect-free read (field / const / method-group / type) — never a property
    // (getter) or event. The bound symbol, not the syntax, decides: `a.Field` (pure) and `a.Prop`
    // (impure) share the same shape.
    private static bool MemberAccessIsSideEffectFree(
        MemberAccessExpressionSyntax memberAccess,
        SemanticModel model)
        => IsSideEffectFree(
            memberAccess.Expression,
            model)
            && IsPureSymbolReference(
                model,
                memberAccess.Name);

    // The prefix unary operators that merely transform a value without an observable effect:
    // `!`, unary `-`/`+`, and bitwise `~`. (`++`/`--` are SyntaxKind.PreIncrement/Decrement —
    // NOT in this set — so a pre-increment RHS falls through to the impure default.)
    private static bool IsPureUnaryOperator(
        PrefixUnaryExpressionSyntax prefixUnary)
        => prefixUnary
            .Kind() is SyntaxKind.LogicalNotExpression
                or SyntaxKind.UnaryMinusExpression
                or SyntaxKind.UnaryPlusExpression
                or SyntaxKind.BitwiseNotExpression;
}
