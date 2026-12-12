using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an invocation expression: <c>receiver(args)</c>,
/// <c>obj.Method(args)</c>. Spec § 4.3 (chop_always argument list when ≥ 1
/// argument), § 4.4 (method-/member-access chain of 2+ <c>.</c> operators chops
/// with outdented dots).
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. Chain-chop detection is shared with
/// <see cref="MemberAccessVisitor"/> through <see cref="ChainChop"/>: when this
/// invocation is the root of a chain of 2+ <c>.</c> operators the layout chops, the
/// receiver on the first line and each <c>.Method(args)</c> / <c>.Name</c> segment on
/// its own line with the dot indented a flat one level (+4) from the receiver line —
/// every indent a whole multiple of 4. Single-call invocations skip chain detection
/// entirely and render as
/// <c>[receiver][argument-list]</c>.
///
/// <para>
/// <c>?.</c>-chains (<c>obj?.A().B()</c>) are NOT detected here because Roslyn shapes
/// them as a <see cref="ConditionalAccessExpressionSyntax"/> at the top of the chain.
/// They render via <see cref="ConditionalAccessVisitor"/> inline today.
/// </para>
/// </remarks>
internal static class InvocationVisitor
{
    public static Doc Build(
        InvocationExpressionSyntax invocation)
        => IsCompileTimeOperator(
            invocation)
            ? new DocText(
                NormalizedText
                    .SafeNormalizedText(
                        invocation)
                    .Trim())
            : ChainChop.TryBuild(invocation) ?? BuildSimple(invocation);

    private static DocConcat BuildSimple(
        InvocationExpressionSyntax invocation)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        invocation.Expression),
                ArgumentListVisitor
                    .Build(
                        invocation.ArgumentList),
            ]);

    /// <summary>
    /// True for the compile-time pseudo-invocations — <c>nameof(x)</c> (and any
    /// future keyword-shaped operator parsed as an invocation). They are atoms,
    /// not calls (#305 ruling, 2026-08-28): never chopped internally
    /// (<c>nameof(</c> ⏎ <c>value)</c> read as mangled) and never a reason for
    /// an outer list to wrap. <c>typeof</c>/<c>sizeof</c>/<c>default</c> are
    /// their own syntax kinds and already render inline.
    /// </summary>
    internal static bool IsCompileTimeOperator(
        InvocationExpressionSyntax invocation)
        => invocation
            .Expression is IdentifierNameSyntax
        {
            Identifier.Text: "nameof"
        };
}
