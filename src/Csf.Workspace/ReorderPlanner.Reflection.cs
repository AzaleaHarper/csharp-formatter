using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <content>Members reached by reflection, whose parameter order is read at run time.</content>
internal sealed partial class ReorderPlanner
{
    // The DynamicallyAccessedMemberTypes bits that reach methods, constructors with parameters
    // and properties (indexers among them). All (-1) sets every bit.
    private const int EveryMemberKind
        = -1;

    private const int ReflectedConstructorKinds
        = 0x104006;

    private const int ReflectedMethodKinds
        = 0x8018;

    private const int ReflectedPropertyKinds
        = 0x40600;

    // A type argument to a type parameter marked [DynamicallyAccessedMembers] is reflected
    // over: UseMiddleware<T> finds T's Invoke and requires the HttpContext first, MapHub<T>
    // calls T's methods with the client's arguments in order. The attribute names the member
    // kinds reached, and those keep their parameter order: nothing in the source calls them
    // for the rewriter to fix. A dependency-injection registration fills a constructor by
    // type, but csf cannot tell it from an activator that passes by position, so the marked
    // kind decides. A generic that binds to nothing blocks every member of the types its
    // arguments spell, as a `typeof` that binds to nothing does.
    private void InspectReflectedTypeArguments(
        SemanticModel model,
        TypeArgumentListSyntax typeArgumentList)
    {
        if (typeArgumentList.Parent is not GenericNameSyntax genericName)
        {
            return;
        }

        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                genericName);

        var generics
            = symbolInfo
                .CandidateSymbols
                .Prepend(symbolInfo.Symbol)
                .OfType<ISymbol>()
                .Where(
                    symbol => symbol is IMethodSymbol
                        or INamedTypeSymbol
                        {
                            TypeKind: not TypeKind.Error,
                        })
                .ToList();

        foreach (var generic in generics)
        {
            var (typeParameters,
                 typeArguments)
                = generic switch
                {
                    // A reduced extension call (`app.UseMiddleware<T>()`) has type parameters of
                    // its own that carry no attributes: the marks are on the method it was
                    // reduced from, whose type parameters match the call's type arguments.
                    IMethodSymbol method => (
                        (method.ReducedFrom ?? method).TypeParameters,
                        method.TypeArguments),
                    INamedTypeSymbol type => (type.TypeParameters,
                                              type.TypeArguments),
                    _ => ([],
                          []),
                };

            for (var index = 0;
                 index < typeParameters.Length
                     && index < typeArguments.Length;
                 index++)
            {
                if (DynamicallyAccessedMemberKinds(
                    typeParameters[index]) is not 0 and var kinds
                    && typeArguments[index] is INamedTypeSymbol
                    {
                        TypeKind: not TypeKind.Error,
                    } reflectedType)
                {
                    BlockMembersReflectedOver(
                        kinds,
                        reflectedType);
                }
            }
        }

        if (generics.Count > 0)
        {
            return;
        }

        foreach (var typeArgument in typeArgumentList.Arguments)
        {
            if (SpelledTypeName(
                model,
                typeArgument) is not { } typeName)
            {
                continue;
            }

            BlockByName(
                typeArgument,
                UnboundReferenceKind.ReflectedType,
                typeName,
                _candidateNames.FamilyKeysForDeclaringTypeName(typeName));
        }
    }

    // Matched by name: a library targeting an older framework declares its own copy of the
    // attribute in the same namespace.
    private static int DynamicallyAccessedMemberKinds(
        ITypeParameterSymbol typeParameter)
    {
        foreach (var attribute in typeParameter.GetAttributes())
        {
            if (attribute.AttributeClass is
                {
                    Name: "DynamicallyAccessedMembersAttribute",
                } attributeClass
                && attributeClass
                    .ContainingNamespace
                    .ToDisplayString()
                    == "System.Diagnostics.CodeAnalysis"
                && attribute.ConstructorArguments is
                [

                    {
                        Value: int kinds,
                    },
                ])
            {
                return kinds;
            }
        }

        return 0;
    }

    // `typeof(T)` hands T to code that can call its members by reflection, in parameter
    // order: a template engine calls each method of a registered filter type with the
    // template's arguments, Activator.CreateInstance(typeof(T), a, b) a constructor with
    // (a, b). No call site exists for the rewriter to fix. A `typeof` that binds to no type
    // blocks by the name it spells (through an alias, the alias's target), as a call that
    // binds to nothing does.
    private void InspectTypeOf(
        SemanticModel model,
        TypeOfExpressionSyntax typeOf)
    {
        var symbolInfo
            = SymbolInfoConfirmingEmpty(
                ref model,
                typeOf.Type);

        var types
            = symbolInfo
                .CandidateSymbols
                .Prepend(symbolInfo.Symbol)
                .OfType<INamedTypeSymbol>()
                .Where(
                    type => type.TypeKind != TypeKind.Error)
                .ToList();

        foreach (var type in types)
        {
            BlockMembersReflectedOver(
                EveryMemberKind,
                type);
        }

        if (types.Count > 0
            || SpelledTypeName(
                model,
                typeOf.Type) is not { } typeName)
        {
            return;
        }

        BlockByName(
            typeOf,
            UnboundReferenceKind.ReflectedType,
            typeName,
            _candidateNames.FamilyKeysForDeclaringTypeName(typeName));
    }

    // Inherited methods and indexers too (reflection over public members sees them), and
    // the type's own constructors. PublicParameterlessConstructor alone reaches nothing that
    // could reorder.
    private void BlockMembersReflectedOver(
        int kinds,
        INamedTypeSymbol type)
    {
        var methods
            = (kinds & ReflectedMethodKinds)
            != 0;

        var constructors
            = (kinds & ReflectedConstructorKinds)
            != 0;

        var indexers
            = (kinds & ReflectedPropertyKinds)
            != 0;

        for (var current = type.OriginalDefinition;
             current is not null;
             current
                 = current.BaseType?.OriginalDefinition)
        {
            foreach (var member in current.GetMembers())
            {
                if (member switch
                    {
                        IMethodSymbol
                        {
                            MethodKind: MethodKind.Constructor,
                        } => constructors
                            && SymbolEqualityComparer.Default
                                .Equals(
                                    current,
                                    type.OriginalDefinition),
                        IMethodSymbol => methods,
                        IPropertySymbol
                        {
                            IsIndexer: true,
                        } => indexers,
                        _ => false,
                    })
                {
                    BlockIfCandidate(member);
                }
            }
        }
    }

    // Through an alias, the alias's target, resolved or not.
    private static string? SpelledTypeName(
        SemanticModel model,
        TypeSyntax type)
        => type is IdentifierNameSyntax identifier
        && model.GetAliasInfo(identifier)?.Target is { } aliasTarget
        ? aliasTarget.Name
        : TypeSimpleName(type);
}
