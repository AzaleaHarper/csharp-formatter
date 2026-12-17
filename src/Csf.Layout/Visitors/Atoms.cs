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
    /// <summary>
    /// True when every index of <paramref name="argumentList"/> is an atom, so the
    /// brackets have nothing that could break (<c>[0]</c>, <c>[i, j]</c>).
    /// </summary>
    public static bool EveryIndexIsAnAtom(
        BracketedArgumentListSyntax argumentList)
    {
        foreach (var argument in argumentList.Arguments)
        {
            if (!IsAtom(
                argument.Expression))
            {
                return false;
            }
        }

        return true;
    }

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
                or FieldExpressionSyntax
                or TypeSyntax => true,
            MemberAccessExpressionSyntax memberAccess => IsHead(
                memberAccess.Expression),
            ConditionalAccessExpressionSyntax conditionalAccess => IsHead(
                conditionalAccess.Expression)
                && IsAtomConditionalTail(
                    conditionalAccess.WhenNotNull),
            InvocationExpressionSyntax invocation => IsAtomCall(
                invocation),
            BaseObjectCreationExpressionSyntax
            {
                ArgumentList: null
                    or
                    {
                        Arguments.Count: 0,
                    },
                Initializer: null,
            } => true,
            CollectionExpressionSyntax
            {
                Elements.Count: 0,
            } => true,
            ElementAccessExpressionSyntax elementAccess => IsAtom(
                elementAccess.Expression)
                && EveryIndexIsAnAtom(
                    elementAccess.ArgumentList),
            DeclarationExpressionSyntax
            {
                Designation: SingleVariableDesignationSyntax or DiscardDesignationSyntax,
            } => true,
            PrefixUnaryExpressionSyntax prefix => IsAtom(
                prefix.Operand),
            PostfixUnaryExpressionSyntax postfix => IsAtom(
                postfix.Operand),
            CastExpressionSyntax cast => IsAtom(
                cast.Expression),
            AwaitExpressionSyntax @await => IsAtom(
                @await.Expression),
            RefExpressionSyntax @ref => IsAtom(
                @ref.Expression),
            CheckedExpressionSyntax @checked => IsAtom(
                @checked.Expression),
            // A range's ends cannot break apart from its `..`, so a range of atoms (`1..^1`,
            // `2..`, `..`) is one index as `^1` is.
            RangeExpressionSyntax range => IsAtomOrAbsent(
                range.LeftOperand)
                && IsAtomOrAbsent(
                    range.RightOperand),
            // `x is int[] [1, 2]` parses as an `is` with an array-type right operand; its
            // elements chop, so it is the one type test with parts.
            BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AsExpression or (int)SyntaxKind.IsExpression,
                Left: var tested,
                Right: TypeSyntax type,
            } => IsAtom(
                tested)
                && !ArrayTypeListPatternVisitor.IsArrayTypeListPattern(
                    type),
            IsPatternExpressionSyntax isPattern => IsAtom(
                isPattern.Expression)
                && IsAtomPattern(
                    isPattern.Pattern),
            _ => false,
        };

    private static bool IsAtomOrAbsent(
        ExpressionSyntax? operand)
        => operand is null
        || IsAtom(
            operand);

    // The one link after `?.` that makes the access an atom: a member (`o?.Ok`), an
    // element (`o?[0]`, `o?.Items[i]`) with atom indexes, or a call with an empty argument
    // list (`o?.Reset()`), as after `.`.
    private static bool IsAtomConditionalTail(
        ExpressionSyntax whenNotNull)
        => whenNotNull switch
        {
            MemberBindingExpressionSyntax => true,
            ElementBindingExpressionSyntax elementBinding => EveryIndexIsAnAtom(
                elementBinding.ArgumentList),
            ElementAccessExpressionSyntax
            {
                Expression: MemberBindingExpressionSyntax,
                ArgumentList: var indexes,
            } => EveryIndexIsAnAtom(
                indexes),
            InvocationExpressionSyntax
            {
                Expression: MemberBindingExpressionSyntax,
                ArgumentList.Arguments.Count: 0,
            } => true,
            _ => false,
        };

    // `nameof(x)` and its kin are operators, not calls; a call with an empty argument list
    // has nothing that could break, so on a bare name (`Reset()`), a type (`Guid.NewGuid()`)
    // or any other head (`o.Reset()`, `base.Sound()`) it is an atom, where `Make(1).Reset()`
    // and `this.Items.Clear()` are chains (spec § 3, § 4).
    private static bool IsAtomCall(
        InvocationExpressionSyntax invocation)
        => InvocationVisitor.IsCompileTimeOperator(
            invocation)
        || invocation
            .ArgumentList
            .Arguments
            .Count
            == 0
            && invocation.Expression switch
            {
                IdentifierNameSyntax or GenericNameSyntax => true,
                MemberAccessExpressionSyntax memberAccess => IsHead(
                    memberAccess.Expression),
                _ => false,
            };

    // The receiver of a single link: a name, `this`, `base`, `field`, a type or an
    // argument-free call on a bare name (`Make()`), an index on one of those included
    // (`grid[row].Length`: the index is glued to its receiver, spec § 3 exception 3); not a
    // link itself, so `o.Id` and `o.Reset()` are atoms and `o.Owner.Id` and
    // `this.Items.Clear()` chains of two. A dotted name that resolves to a type or a
    // namespace (`System.Console`) is one name (spec § 4).
    private static bool IsHead(
        ExpressionSyntax receiver)
        => receiver switch
        {
            IdentifierNameSyntax
                or ThisExpressionSyntax
                or BaseExpressionSyntax
                or FieldExpressionSyntax
                or PredefinedTypeSyntax
                or QualifiedNameSyntax
                or AliasQualifiedNameSyntax
                or GenericNameSyntax => true,
            MemberAccessExpressionSyntax => IsTypeOrNamespace(
                receiver),
            ElementAccessExpressionSyntax elementAccess => IsHead(
                elementAccess.Expression)
                && EveryIndexIsAnAtom(
                    elementAccess.ArgumentList),
            InvocationExpressionSyntax
            {
                Expression: IdentifierNameSyntax or GenericNameSyntax,
                ArgumentList.Arguments.Count: 0,
            } => true,
            _ => false,
        };

    private static bool IsTypeOrNamespace(
        ExpressionSyntax receiver)
        => !ReceiverClassifier.ReceiverChops(
            receiver);

    /// <summary>
    /// A pattern with no sub-pattern: <c>null</c>, <c>not null</c>, <c>&gt; 0</c>,
    /// <c>int n</c>, <c>var x</c>, <c>_</c>, <c>T</c>.
    /// </summary>
    public static bool IsAtomPattern(
        PatternSyntax pattern)
        => pattern switch
        {
            ConstantPatternSyntax constant => IsAtom(
                constant.Expression),
            RelationalPatternSyntax relational => IsAtom(
                relational.Expression),
            UnaryPatternSyntax unary => IsAtomPattern(
                unary.Pattern),
            DeclarationPatternSyntax
                or DiscardPatternSyntax
                or TypePatternSyntax => true,
            VarPatternSyntax
            {
                Designation: SingleVariableDesignationSyntax or DiscardDesignationSyntax,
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
                    NormalizedText.SafeFlatText(
                        atom)),
                CommentVisitor.OwnedTrailingComment(
                    atom),
            ]);
}
