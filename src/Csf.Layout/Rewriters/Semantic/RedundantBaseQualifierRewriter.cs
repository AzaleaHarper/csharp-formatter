using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a redundant <c>base.</c> qualifier — <c>base.X</c> → <c>X</c> — but ONLY when
/// the unqualified form provably binds to the SAME member the qualifier names.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: dropping <c>base.</c> is a silent behaviour change whenever the
/// unqualified name resolves to a DIFFERENT member — the code compiles cleanly either
/// way, so neither the build nor the corpus gate would catch it. If <c>X</c> is
/// overridden (virtual / override) or <c>new</c>-hidden in a derived type, the bare name
/// binds to the derived member, not the base one; the worst case is inside an override,
/// where <c>base.M()</c> with the qualifier dropped calls <c>M()</c> itself — infinite
/// recursion.
/// </para>
/// <para>
/// The rewriter therefore removes the qualifier only when a <see cref="SemanticModel"/>
/// is available, <c>base.X</c> binds to a symbol, and a SPECULATIVE bind of the
/// unqualified form at the same position resolves to that exact same symbol. The
/// speculation mirrors the syntactic role: a <c>base.M(args)</c> invocation re-binds the
/// whole invocation with <c>base.</c> stripped (a bare method group alone is not a value,
/// so binding the name in isolation fails overload resolution and would wrongly keep
/// every call); a plain <c>base.Prop</c> / <c>base.Field</c> re-binds the bare name as an
/// expression. Any doubt — no model, a null symbol on either side, or a different
/// speculative result — keeps <c>base.</c> unchanged, which inherently covers override,
/// <c>new</c>-hiding, and the recursion-in-override trap (in an override the unqualified
/// name binds to the override, ≠ the base member, so it is kept). A method group used as
/// a delegate value (<c>Action a = base.M;</c>) also binds to a null symbol and is kept.
/// </para>
/// <para>
/// DISPATCH GUARD: the speculative bind compares symbols at compile time, but <c>base.M()</c>
/// is a NON-virtual call to the member it names while a bare <c>M()</c> dispatches
/// virtually, to the most-derived override in the object's run-time type. In a class with
/// a subclass that overrides <c>M</c>, the two bind to the same symbol and still call
/// different methods (<c>base.Sound()</c> in <c>Dog</c> calls <c>Animal.Sound</c>; a bare
/// <c>Sound()</c> in a <c>Puppy</c> calls <c>Puppy.Sound</c>). So <c>base.</c> is kept
/// whenever the member can still be overridden below the class holding the call — it is
/// virtual, abstract, or an override that is not sealed (a method, property or event) —
/// unless that class cannot be derived from (a sealed class or a struct), where the
/// speculative bind alone decides.
/// </para>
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

        // Only `base.X` is in scope; `this.X` / `expr.X` are left to other rewriters.
        if (!(node.Expression is BaseExpressionSyntax))
        {
            return memberAccessExpressionSyntax;
        }

        // UnqualifiedFormBindsToSameMember reads `node` (the ORIGINAL), because the
        // SemanticModel is bound to the pre-pass tree; the rewritten copy is detached. The
        // bare name carries the whole member access's outer trivia so layout is preserved.
        if (!UnqualifiedFormBindsToSameMember(
            node))
        {
            return memberAccessExpressionSyntax;
        }

        return BareNameOf(
            memberAccessExpressionSyntax)
            .WithLeadingTrivia(
                memberAccessExpressionSyntax.GetLeadingTrivia())
            .WithTrailingTrivia(
                memberAccessExpressionSyntax.GetTrailingTrivia());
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

        if (CanBeOverriddenBelowTheCall(node, baseMember))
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

    // `base.X` reaches the member it names; a bare `X` reaches the most-derived override of
    // it in the object's run-time type. The two differ whenever a class below the one holding
    // the call can override the member: it is virtual, abstract or an override not sealed,
    // and the class holding the call is neither sealed nor a struct.
    private bool CanBeOverriddenBelowTheCall(
        SyntaxNode call,
        ISymbol member)
    {
        var isOverridable
            = member
                .IsVirtual
                || member
                    .IsAbstract
                || member.IsOverride && !member.IsSealed;

        if (!isOverridable)
        {
            return false;
        }

        return !CannotBeDerivedFrom(
            ContainingTypeOf(
                call));
    }

    // A sealed class or a struct has no subclass to override anything; an unknown type is
    // taken to have one.
    private static bool CannotBeDerivedFrom(
        INamedTypeSymbol? type)
        => type is not null
            && (type.IsSealed || type.IsValueType);

    // The type whose instance `base` refers to: the type declaring the member (or the
    // lambda's or local function's member) that holds the call.
    private INamedTypeSymbol? ContainingTypeOf(
        SyntaxNode call)
    {
        var enclosingSymbol
            = _model
                .GetEnclosingSymbol(
                    call.SpanStart);

        return enclosingSymbol as INamedTypeSymbol
            ?? enclosingSymbol
                ?.ContainingType;
    }

    // What the unqualified form would bind to at this position. A method call speculates
    // the WHOLE invocation with `base.` stripped, so overload resolution runs exactly as
    // it would for `M(args)`; everything else speculates the bare name as an expression.
    private ISymbol? SpeculativeUnqualifiedSymbol(
        MemberAccessExpressionSyntax node)
    {
        var simpleNameSyntax
            = BareNameOf(
                node);

        if (node.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == node)
        {
            return _model
                .GetSpeculativeSymbolInfo(
                    invocation.SpanStart,
                    invocation
                        .WithExpression(
                            simpleNameSyntax),
                    SpeculativeBindingOption.BindAsExpression)
                .Symbol;
        }

        return _model
            .GetSpeculativeSymbolInfo(
                node.SpanStart,
                simpleNameSyntax,
                SpeculativeBindingOption.BindAsExpression)
            .Symbol;
    }

    // The bare name as a standalone expression, preserving an explicit type-argument list
    // (`base.Foo<int>` → `Foo<int>`) by reusing the original GenericNameSyntax; a plain
    // member uses a fresh IdentifierName carrying just the name token.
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
