using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a <c>base.</c> qualifier when the unqualified name provably binds to the same
/// member and reaches the same method at run time (spec § 12).
/// </summary>
/// <remarks>
/// Dropping <c>base.</c> is a silent behaviour change whenever the bare name resolves to a
/// different member (an override or a <c>new</c>-hidden member): the code compiles either way,
/// so no build or test gate would catch it, and inside an override <c>base.M()</c> turned into
/// <c>M()</c> recurses forever. The qualifier therefore goes only when a speculative bind of
/// the unqualified form at the same position yields the very same symbol; any doubt (no symbol
/// on either side, including a method group used as a delegate value) keeps it.
/// </remarks>
public sealed class RedundantBaseQualifierRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public RedundantBaseQualifierRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitMemberAccessExpression(
        MemberAccessExpressionSyntax node)
    {
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)base
                .VisitMemberAccessExpression(
                    node)!;

        if (!(node.Expression is BaseExpressionSyntax))
        {
            return memberAccessExpressionSyntax;
        }

        // Binding reads the original node: the model is bound to the pre-pass tree.
        if (!UnqualifiedFormBindsToSameMember(
            node))
        {
            return memberAccessExpressionSyntax;
        }

        return BareNameOf(
            memberAccessExpressionSyntax)
            .WithLeadingTrivia(
                memberAccessExpressionSyntax
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                memberAccessExpressionSyntax
                    .GetTrailingTrivia());
    }

    private bool UnqualifiedFormBindsToSameMember(
        MemberAccessExpressionSyntax node)
    {
        var baseMember
            = _model
                .GetSymbolInfo(
                    node)
                .Symbol;

        if (baseMember is null)
        {
            return false;
        }

        if (CanBeOverriddenBelowTheCall(
            node,
            baseMember))
        {
            return false;
        }

        var unqualifiedSymbol
            = SpeculativeUnqualifiedSymbol(
                node);

        if (unqualifiedSymbol is null)
        {
            return false;
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                unqualifiedSymbol,
                baseMember);
    }

    // The speculative bind compares symbols at compile time, but `base.M()` is a non-virtual
    // call while a bare `M()` dispatches to the most-derived override of the run-time type:
    // the two bind alike and still call different methods wherever a class below the one
    // holding the call can override the member.
    private bool CanBeOverriddenBelowTheCall(
        SyntaxNode call,
        ISymbol member)
    {
        var isOverridable
            = member
                .IsVirtual
                || member
                    .IsAbstract
                || member
                    .IsOverride
                    && !member
                        .IsSealed;

        if (!isOverridable)
        {
            return false;
        }

        return !CannotBeDerivedFrom(
            ContainingTypeOf(
                call));
    }

    // An unknown type is taken to have a subclass.
    private static bool CannotBeDerivedFrom(
        INamedTypeSymbol? type)
        => type is not null
            && (type
                .IsSealed
                || type
                    .IsValueType);

    // Inside a lambda or local function the enclosing symbol is a method, not the type.
    private INamedTypeSymbol? ContainingTypeOf(
        SyntaxNode call)
    {
        var enclosingSymbol
            = _model
                .GetEnclosingSymbol(
                    call
                        .SpanStart);

        return enclosingSymbol as INamedTypeSymbol
            ?? enclosingSymbol
                ?.ContainingType;
    }

    // A call speculates the whole invocation with `base.` stripped: a bare method group is not
    // a value, so binding the name alone would fail overload resolution and wrongly keep every
    // call.
    private ISymbol? SpeculativeUnqualifiedSymbol(
        MemberAccessExpressionSyntax node)
    {
        var simpleNameSyntax
            = BareNameOf(
                node);

        if (node
            .Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == node)
        {
            return _model
                .GetSpeculativeSymbolInfo(
                    invocation
                        .SpanStart,
                    invocation
                        .WithExpression(
                            simpleNameSyntax),
                    SpeculativeBindingOption.BindAsExpression)
                .Symbol;
        }

        return _model
            .GetSpeculativeSymbolInfo(
                node
                    .SpanStart,
                simpleNameSyntax,
                SpeculativeBindingOption.BindAsExpression)
            .Symbol;
    }

    private static SimpleNameSyntax BareNameOf(
        MemberAccessExpressionSyntax node)
    {
        if (node
                .Name is GenericNameSyntax genericName)
        {
            return genericName;
        }

        return SyntaxFactory
            .IdentifierName(
                node
                    .Name
                    .Identifier);
    }
}
