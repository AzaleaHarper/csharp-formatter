using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Classifies the <em>receiver</em> of a member-access chain link — the expression
/// immediately to the left of the dot — as either a TYPE reference (static member
/// access, e.g. <c>Guid</c> in <c>Guid.NewGuid()</c>) or a VALUE / instance (a local,
/// parameter, field, property, call result, <c>this</c>, <c>new X()</c>, a literal …).
/// </summary>
/// <remarks>
/// This is the per-link chain-chop rule (spec § 4.4, refined): a <c>.Member</c> link
/// whose receiver is a value chops onto its own continuation line; a link whose
/// receiver is a type stays inline, attached to the type name.
/// <para>
/// Classification prefers the ambient <see cref="SemanticContext.Current"/> model: the
/// receiver's <see cref="SymbolInfo.Symbol"/> being an <see cref="ITypeSymbol"/> or
/// <see cref="INamespaceSymbol"/> means a static access. When no model is available, or
/// the symbol does not resolve, it falls back to an identifier-casing heuristic — an
/// <see cref="IdentifierNameSyntax"/> starting with an upper-case letter is treated as a
/// type; every non-identifier receiver (an invocation, <c>new</c>, a literal, a
/// parenthesized expression, an element access, <c>this</c> / <c>base</c>) is a value.
/// </para>
/// </remarks>
internal static class ReceiverClassifier
{
    /// <summary>
    /// True when the chain link with the given <paramref name="receiver"/> should chop
    /// onto its own continuation line — i.e. the receiver is a value / instance, not a
    /// type reference.
    /// </summary>
    public static bool ReceiverChops(
        ExpressionSyntax receiver)
        => !ReceiverIsType(receiver);

    /// <summary>
    /// True when <paramref name="receiver"/> is a type or namespace reference (the link
    /// is a static member access and stays inline).
    /// </summary>
    private static bool ReceiverIsType(
        ExpressionSyntax receiver)
    {
        // A predefined-type keyword (`int.Parse`, `string.Join`) always binds to its
        // special type: the semantic answer is "type" unconditionally, and the casing
        // fallback agrees — so answer without the symbol query.
        if (receiver is PredefinedTypeSyntax)
        {
            return true;
        }

        // A receiver whose syntactic FORM already proves it denotes a value never needs
        // the symbol query: only a name-shaped expression (identifier, generic name,
        // member access, alias-qualified name) can bind to a type or namespace, so for
        // an invocation / object creation / literal / element access / `this` / etc. the
        // semantic path could only ever return a non-type symbol (→ value) or null (→
        // the casing fallback, which classifies every non-identifier as a value). Both
        // roads lead to "value", so skipping the bind is decision-identical — and in a
        // fluent chain every link's receiver past the first is an invocation, making
        // this the chain-chop hot path.
        if (ReceiverFormIsAlwaysValue(receiver))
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

    /// <summary>
    /// True when <paramref name="receiver"/>'s syntactic form guarantees a value —
    /// expression shapes the language never binds to a type or namespace symbol.
    /// Name-shaped receivers (identifier, generic name, member access, alias-qualified
    /// name) and anything not listed keep the semantic query.
    /// </summary>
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
    /// Asks the ambient semantic model whether <paramref name="receiver"/> binds to a
    /// type or namespace. Returns null when there is no model or the symbol does not
    /// resolve, so the caller falls back to the casing heuristic.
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

        return iSymbol is ITypeSymbol
            or INamespaceSymbol;
    }

    /// <summary>
    /// The model-free fallback: a predefined-type keyword (<c>int</c>, <c>string</c> …)
    /// is unambiguously a type; a simple identifier whose first letter is upper-case is
    /// treated as a type; any other receiver — a lower-case identifier, or any other
    /// non-identifier expression (an invocation, <c>new</c>, a literal, a parenthesized
    /// expression, an element access, <c>this</c> / <c>base</c>) — is treated as a value.
    /// </summary>
    private static bool CasingHeuristicSaysType(
        ExpressionSyntax receiver)
        => receiver switch
        {
            PredefinedTypeSyntax => true,
            IdentifierNameSyntax identifierName => IdentifierLooksLikeType(
                identifierName),
            _ => false,
        };

    /// <summary>
    /// True when <paramref name="identifierName"/>'s first letter is upper-case — the
    /// casing convention that distinguishes a type name from a local / parameter.
    /// </summary>
    private static bool IdentifierLooksLikeType(
        IdentifierNameSyntax identifierName)
    {
        var text
            = identifierName
                .Identifier
                .ValueText;

        return text.Length > 0
            && char
                .IsUpper(
                    text[0]);
    }
}
