using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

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
    // GetEntryPoint returns null); the semantic arm is forward-looking defense.
    public static bool IsProgramEntryPoint(
        IMethodSymbol methodSymbol,
        SemanticModel model)
        => SymbolEqualityComparer
            .Default
            .Equals(
                methodSymbol,
                model
                    .Compilation
                    .GetEntryPoint(
                        default))
            || methodSymbol.IsStatic && methodSymbol.Name == "Main";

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
        => member.ContainingType is { } containingType && containingType.GetAttributes().Any(attributeData => AttributeNameIn(attributeData, TypeLevelSerializationMarkers));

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
                .AttributeClass?.Name;

        if (attributeName is null)
        {
            return false;
        }

        return names.Contains(attributeName) || names.Contains(StripAttributeSuffix(attributeName));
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
    /// constructor, a partial-method declaration, an <c>extern</c>/<c>[DllImport]</c>
    /// method, an operator/conversion, or the program entry point.
    /// </summary>
    public static bool IsRemovableShape(
        ISymbol member,
        SemanticModel model)
    {
        if (member.DeclaredAccessibility != Accessibility.Private)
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

    // The method-only structural exclusions (constructors, partial-method declarations,
    // extern/DllImport, operators/conversions, entry point). Fields never reach here.
    private static bool MethodShapeIsRemovable(
        IMethodSymbol methodSymbol,
        SemanticModel model)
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

        if (methodSymbol.IsExtern
            || methodSymbol.IsPartialDefinition)
        {
            return false;
        }

        return !IsProgramEntryPoint(
            methodSymbol,
            model);
    }
}
