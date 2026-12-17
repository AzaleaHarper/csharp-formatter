using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Classifies the receiver of a chain link as a type, whose link stays inline, or a value,
/// whose link chops (spec § 4).
/// </summary>
/// <remarks>
/// The ambient <see cref="SemanticContext.Current"/> model decides; without one, or when the
/// symbol does not resolve, an identifier starting with an upper-case letter counts as a type,
/// a dotted name of such parts too except before a call, where its last part is a type's
/// member, and every other receiver as a value (spec § 4).
/// </remarks>
internal static class ReceiverClassifier
{
    /// <summary>
    /// True when the link with this <paramref name="receiver"/> chops onto its own line: the
    /// receiver is a value, not a type.
    /// </summary>
    public static bool ReceiverChops(
        ExpressionSyntax receiver)
        => !ReceiverIsType(
            receiver);

    private static bool ReceiverIsType(
        ExpressionSyntax receiver)
    {
        // A predefined-type keyword always binds to its special type, so the symbol query is
        // skipped.
        if (receiver is PredefinedTypeSyntax)
        {
            return true;
        }

        // Only a name-shaped expression can bind to a type or namespace, so for these forms
        // the symbol query could only answer value (or null, where the casing fallback says
        // value too). In a fluent chain every receiver past the first is an invocation, so
        // this is the chain-chop hot path.
        if (ReceiverFormIsAlwaysValue(
            receiver))
        {
            return false;
        }

        if (TrySemanticClassification(
            receiver) is { } semanticResult)
        {
            return semanticResult;
        }

        return CasingHeuristicSaysType(
            receiver);
    }

    private static bool ReceiverFormIsAlwaysValue(
        ExpressionSyntax receiver)
        => receiver is InvocationExpressionSyntax
        or BaseObjectCreationExpressionSyntax
        or LiteralExpressionSyntax
        or InterpolatedStringExpressionSyntax
        or ElementAccessExpressionSyntax
        or ConditionalAccessExpressionSyntax
        or ThisExpressionSyntax
        or AwaitExpressionSyntax
        or TypeOfExpressionSyntax
        or TupleExpressionSyntax
        or ArrayCreationExpressionSyntax
        or ImplicitArrayCreationExpressionSyntax
        or CollectionExpressionSyntax
        or AnonymousObjectCreationExpressionSyntax;

    /// <summary>
    /// Null when there is no model or the symbol does not resolve; the caller then falls back
    /// to the casing heuristic.
    /// </summary>
    private static bool? TrySemanticClassification(
        ExpressionSyntax receiver)
    {
        var semanticModel
            = SemanticContext.Current;

        if (semanticModel is null)
        {
            return null;
        }

        if (receiver.SyntaxTree != semanticModel.SyntaxTree)
        {
            return null;
        }

        var iSymbol
            = semanticModel
                .GetSymbolInfo(
                    receiver)
                .Symbol;

        if (iSymbol is null)
        {
            return null;
        }

        if (NamesItsOwnUnresolvedType(
            receiver,
            iSymbol))
        {
            return OnlyTheTypeCanBeMeant(
                receiver,
                iSymbol);
        }

        return iSymbol is ITypeSymbol or INamespaceSymbol;
    }

    /// <summary>
    /// True when <paramref name="receiver"/> is a simple name bound to a property, field, local
    /// or parameter whose type has the same name and does not resolve (the C# "Color Color"
    /// rule, language spec § 12.8.7.2). With the type resolved the model answers for the member
    /// the code reaches; with it unresolved, as when a file is formatted without its project,
    /// the name can only bind to the variable, so the model reads the type's members as the
    /// variable's.
    /// </summary>
    private static bool NamesItsOwnUnresolvedType(
        ExpressionSyntax receiver,
        ISymbol symbol)
        => receiver is IdentifierNameSyntax identifierName
        && TypeOf(
            symbol) is
        {
            TypeKind: TypeKind.Error,
        } type
        && type.Name
            == identifierName
                .Identifier
                .ValueText;

    private static ITypeSymbol? TypeOf(
        ISymbol symbol)
        => symbol switch
        {
            IPropertySymbol property => property.Type,
            IFieldSymbol field => field.Type,
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            _ => null,
        };

    /// <summary>
    /// For a name shared by <paramref name="variable"/> and its unresolved type: true where C#
    /// leaves the type as its only meaning, so the receiver is a type; false elsewhere, where
    /// the model's answer, the variable, stands. Only the type can stand where only a constant
    /// can; an instance variable cannot be reached from static code, an initializer or a
    /// constructor initializer; and reading the variable in its own initializer or getter would
    /// read it before it holds a value or call the getter from itself.
    /// </summary>
    private static bool OnlyTheTypeCanBeMeant(
        ExpressionSyntax receiver,
        ISymbol variable)
        => StandsWhereOnlyAConstantCan(
            receiver)
        || IsAnInstanceVariableOutOfReach(
            receiver,
            variable)
        || StandsInItsOwnInitializerOrGetter(
            receiver,
            variable);

    private static bool StandsWhereOnlyAConstantCan(
        ExpressionSyntax receiver)
    {
        SyntaxNode expression
            = receiver;

        while (expression.Parent is ExpressionSyntax or ExpressionElementSyntax)
        {
            expression
                = expression.Parent;
        }

        return expression.Parent switch
        {
            EqualsValueClauseSyntax
            {
                Parent: ParameterSyntax or EnumMemberDeclarationSyntax,
            } => true,
            EqualsValueClauseSyntax
            {
                Parent: VariableDeclaratorSyntax
                {
                    Parent.Parent: FieldDeclarationSyntax field,
                },
            } => field
                .Modifiers
                .Any(
                    SyntaxKind.ConstKeyword),
            EqualsValueClauseSyntax
            {
                Parent: VariableDeclaratorSyntax
                {
                    Parent.Parent: LocalDeclarationStatementSyntax local,
                },
            } => local.IsConst,
            AttributeArgumentSyntax
                or CaseSwitchLabelSyntax
                or ConstantPatternSyntax
                or RelationalPatternSyntax => true,
            _ => false,
        };
    }

    private static bool IsAnInstanceVariableOutOfReach(
        ExpressionSyntax receiver,
        ISymbol variable)
        => variable is (IPropertySymbol or IFieldSymbol)
        and
        {
            IsStatic: false,
        }
        && StandsWhereNoInstanceIsReachable(
            receiver);

    private static bool StandsWhereNoInstanceIsReachable(
        ExpressionSyntax receiver)
    {
        foreach (var ancestor in receiver.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax function
                    when function
                        .Modifiers
                        .Any(
                            SyntaxKind.StaticKeyword):
                case LocalFunctionStatementSyntax localFunction
                    when localFunction
                        .Modifiers
                        .Any(
                            SyntaxKind.StaticKeyword):
                case ConstructorInitializerSyntax:
                case EqualsValueClauseSyntax initializer
                    when InitializesAFieldOrProperty(
                        initializer):
                {
                    return true;
                }
                case MemberDeclarationSyntax member:
                {
                    return member
                        .Modifiers
                        .Any(
                            SyntaxKind.StaticKeyword);
                }
            }
        }

        return false;
    }

    private static bool InitializesAFieldOrProperty(
        EqualsValueClauseSyntax initializer)
        => initializer.Parent is PropertyDeclarationSyntax
        || initializer.Parent
            ?.Parent
            ?.Parent is BaseFieldDeclarationSyntax;

    /// <summary>
    /// The setter is not counted: a setter can read the getter.
    /// </summary>
    private static bool StandsInItsOwnInitializerOrGetter(
        ExpressionSyntax receiver,
        ISymbol variable)
        => variable
            .DeclaringSyntaxReferences
            .Where(
                reference => reference.SyntaxTree == receiver.SyntaxTree)
            .SelectMany(
                reference => ItsInitializerAndGetter(
                    reference.GetSyntax()))
            .Any(
                place => place is not null
                    && place
                        .Span
                        .Contains(
                            receiver.Span));

    private static IEnumerable<SyntaxNode?> ItsInitializerAndGetter(
        SyntaxNode declaration)
        => declaration switch
        {
            VariableDeclaratorSyntax declarator
                =>
                [
                    declarator.Initializer,
                ],
            PropertyDeclarationSyntax property
                =>
                [
                    property.Initializer,
                    property.ExpressionBody,
                    property.AccessorList
                        ?.Accessors
                        .FirstOrDefault(
                            accessor => accessor
                                .IsKind(
                                    SyntaxKind.GetAccessorDeclaration)),
                ],
            _ => [],
        };

    private static bool CasingHeuristicSaysType(
        ExpressionSyntax receiver)
        => receiver switch
        {
            PredefinedTypeSyntax => true,
            // `?.` cannot apply to a type, whatever the name's casing.

            {
                Parent: ConditionalAccessExpressionSyntax,
            } => false,
            IdentifierNameSyntax identifierName => IdentifierLooksLikeType(
                identifierName),
            // Only a type can have a link after a type argument list (`Outer.Builder<int>`).
            MemberAccessExpressionSyntax
            {
                Name: GenericNameSyntax,
            } => true,
            // Casing cannot tell `System.Console` (a namespace's type) from `Console.Out` (a
            // type's member). Before a call, a dotted name the model cannot resolve is read as
            // the shape code with `using` directives has, a type's member, so
            // `Console.Out.WriteLine()` breaks before `.WriteLine` without a model as it does
            // with one (spec § 4); elsewhere, as a type or a namespace
            // (`Environment.SpecialFolder.UserProfile`), so a name is not split in two. A part
            // is a type when its own name reads as one and its left part is one, by the model
            // where that part resolves (`Current.Count`, `Current` a property, is a value)
            // and by casing where it does not.
            MemberAccessExpressionSyntax
            {
                Expression: var left,
                Name: IdentifierNameSyntax name,
            } => IdentifierLooksLikeType(
                name)
                && !IsTheCalledLinksReceiver(
                    receiver)
                && ReceiverIsType(
                    left),
            _ => false,
        };

    private static bool IdentifierLooksLikeType(
        IdentifierNameSyntax identifierName)
    {
        var text
            = identifierName
                .Identifier
                .ValueText;

        return text.Length > 0
            && char.IsUpper(
                text[0]);
    }

    // `System.Console` in `System.Console.WriteLine()`, not in `System.Console.Out.WriteLine()`.
    private static bool IsTheCalledLinksReceiver(
        ExpressionSyntax receiver)
        => receiver.Parent is MemberAccessExpressionSyntax
        {
            Parent: InvocationExpressionSyntax,
        };
}
