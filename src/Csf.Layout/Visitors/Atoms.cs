using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The atoms of spec § 3: expressions with no splittable parts, written whole on one line
/// however long. Where a layout keeps an atom beside the token before it (an initializer
/// member's <c>=</c>, a <c>when</c>) and puts anything deeper on a line of its own, this
/// predicate decides.
/// </summary>
internal static class Atoms
{
    public static bool IsAtom(
        ExpressionSyntax expression)
        => expression switch
        {
            LiteralExpressionSyntax
                or InterpolatedStringExpressionSyntax
                or DefaultExpressionSyntax
                or TypeOfExpressionSyntax
                or SizeOfExpressionSyntax
                or ThisExpressionSyntax
                or BaseExpressionSyntax
                or TypeSyntax => true,
            MemberAccessExpressionSyntax memberAccess => IsHead(
                memberAccess
                    .Expression),
            ConditionalAccessExpressionSyntax conditionalAccess => IsHead(
                conditionalAccess
                    .Expression)
                && IsAtomConditionalTail(
                    conditionalAccess
                        .WhenNotNull),
            InvocationExpressionSyntax invocation => IsAtomCall(
                invocation),
            BaseObjectCreationExpressionSyntax
            {
                ArgumentList: null
                    or
                    {
                        Arguments.Count: 0
                    },
                Initializer: null
            } => true,
            CollectionExpressionSyntax
            {
                Elements.Count: 0
            } => true,
            ElementAccessExpressionSyntax elementAccess => IsAtom(
                elementAccess
                    .Expression)
                && EveryIndexIsAnAtom(
                    elementAccess
                        .ArgumentList),
            DeclarationExpressionSyntax
            {
                Designation: SingleVariableDesignationSyntax
                    or DiscardDesignationSyntax
            } => true,
            PrefixUnaryExpressionSyntax prefix => IsAtom(
                prefix
                    .Operand),
            PostfixUnaryExpressionSyntax postfix => IsAtom(
                postfix
                    .Operand),
            CastExpressionSyntax cast => IsAtom(
                cast
                    .Expression),
            AwaitExpressionSyntax @await => IsAtom(
                @await
                    .Expression),
            RefExpressionSyntax @ref => IsAtom(
                @ref
                    .Expression),
            CheckedExpressionSyntax @checked => IsAtom(
                @checked
                    .Expression),
            BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AsExpression,
                Left: var tested
            } => IsAtom(
                tested),
            IsPatternExpressionSyntax isPattern => IsAtom(
                isPattern
                    .Expression)
                && IsAtomPattern(
                    isPattern
                        .Pattern),
            _ => false,
        };

    /// <summary>
    /// True when every index of <paramref name="argumentList"/> is an atom, so the
    /// brackets have nothing that could break (<c>[0]</c>, <c>[i, j]</c>).
    /// </summary>
    public static bool EveryIndexIsAnAtom(
        BracketedArgumentListSyntax argumentList)
    {
        foreach (var argument in argumentList
            .Arguments)
        {
            if (!IsAtom(
                argument
                    .Expression))
            {
                return false;
            }
        }

        return true;
    }

    // `nameof(x)` and its kin are operators, not calls; a call with an empty argument list
    // on a bare name (`Reset()`) or a type (`Guid.NewGuid()`) has nothing that could break,
    // where `o.Reset()` is a one-link chain with an argument list and breaks (spec § 4).
    private static bool IsAtomCall(
        InvocationExpressionSyntax invocation)
        => InvocationVisitor
            .IsCompileTimeOperator(
                invocation)
            || invocation.ArgumentList.Arguments.Count == 0
                && invocation
                    .Expression switch
                {
                    IdentifierNameSyntax
                        or GenericNameSyntax => true,
                    MemberAccessExpressionSyntax memberAccess => IsTypeOrNamespace(
                        memberAccess
                            .Expression),
                    _ => false,
                };

    // The receiver of a single link: a name, `this`, `base` or a type; not a link itself, so
    // `o.Id` is an atom and `o.Owner.Id` a chain of two. A dotted name that resolves to a
    // type or a namespace (`System.Console`) is one name (spec § 4).
    private static bool IsHead(
        ExpressionSyntax receiver)
        => receiver is IdentifierNameSyntax
            or ThisExpressionSyntax
            or BaseExpressionSyntax
            or PredefinedTypeSyntax
            or QualifiedNameSyntax
            or AliasQualifiedNameSyntax
            or GenericNameSyntax
            || receiver is MemberAccessExpressionSyntax
                && IsTypeOrNamespace(
                    receiver);

    private static bool IsTypeOrNamespace(
        ExpressionSyntax receiver)
        => !ReceiverClassifier
            .ReceiverChops(
                receiver);

    // The one link after `?.` that makes the access an atom: a member (`o?.Ok`) or an
    // element (`o?[0]`, `o?.Items[i]`) with atom indexes; a call, even argument-free, breaks
    // as `o.Reset()` does.
    private static bool IsAtomConditionalTail(
        ExpressionSyntax whenNotNull)
        => whenNotNull switch
        {
            MemberBindingExpressionSyntax => true,
            ElementBindingExpressionSyntax elementBinding => EveryIndexIsAnAtom(
                elementBinding
                    .ArgumentList),
            ElementAccessExpressionSyntax
            {
                Expression: MemberBindingExpressionSyntax,
                ArgumentList: var indexes
            } => EveryIndexIsAnAtom(
                indexes),
            _ => false,
        };

    // A pattern with no sub-pattern: `null`, `not null`, `> 0`, `int n`, `var x`, `_`, `T`.
    private static bool IsAtomPattern(
        PatternSyntax pattern)
        => pattern switch
        {
            ConstantPatternSyntax constant => IsAtom(
                constant
                    .Expression),
            RelationalPatternSyntax relational => IsAtom(
                relational
                    .Expression),
            UnaryPatternSyntax unary => IsAtomPattern(
                unary
                    .Pattern),
            DeclarationPatternSyntax
                or DiscardPatternSyntax
                or TypePatternSyntax => true,
            VarPatternSyntax
            {
                Designation: SingleVariableDesignationSyntax
                    or DiscardDesignationSyntax
            } => true,
            _ => false,
        };

    /// <summary>
    /// An atom's layout: its one-line text, with the same-line comment it owns after its
    /// last token. An atom has no parts to lay out, so the visitors are skipped.
    /// </summary>
    public static DocConcat Text(
        ExpressionSyntax atom)
        => new(
            [
                new DocText(
                    NormalizedText
                        .SafeFlatText(
                            atom)),
                CommentVisitor
                    .OwnedTrailingComment(
                        atom),
            ]);
}
