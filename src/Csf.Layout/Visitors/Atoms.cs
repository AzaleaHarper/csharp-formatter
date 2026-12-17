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
            ConditionalAccessExpressionSyntax
            {
                Expression: var receiver,
                WhenNotNull: MemberBindingExpressionSyntax
                    or InvocationExpressionSyntax
                    {
                        Expression: MemberBindingExpressionSyntax,
                        ArgumentList.Arguments.Count: 0
                    }
            } => IsHead(
                receiver),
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
            ElementAccessExpressionSyntax
            {
                Expression: var receiver,
                ArgumentList.Arguments: [
                    { } index
                ]
            } => IsAtom(
                receiver)
                && IsAtom(
                    index
                        .Expression),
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

    // `nameof(x)` and its kin are operators, not calls; a call with an empty argument list on
    // a head (`Guid.NewGuid()`, `Reset()`) has nothing that could break.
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
                    MemberAccessExpressionSyntax memberAccess => IsHead(
                        memberAccess
                            .Expression),
                    _ => false,
                };

    // The receiver of a single link: a name, `this`, `base` or a type; not a link itself, so
    // `o.Id` is an atom and `o.Owner.Id` a chain of two.
    private static bool IsHead(
        ExpressionSyntax receiver)
        => receiver is IdentifierNameSyntax
            or ThisExpressionSyntax
            or BaseExpressionSyntax
            or PredefinedTypeSyntax
            or QualifiedNameSyntax
            or AliasQualifiedNameSyntax
            or GenericNameSyntax;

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
    /// last token. The chain visitor would split a one-link access (<c>o.Id</c>) from its
    /// receiver (spec § 4), which an atom kept beside <c>=</c> must not do.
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
