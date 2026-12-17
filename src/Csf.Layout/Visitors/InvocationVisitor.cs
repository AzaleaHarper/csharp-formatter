using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an invocation: the argument list chops one per line (spec § 3)
/// and a chain of two or more links chops one link per line (spec § 4).
/// </summary>
internal static class InvocationVisitor
{
    public static Doc Build(
        InvocationExpressionSyntax invocation)
        => IsCompileTimeOperator(
            invocation)
            ? new DocText(
                NormalizedText
                    .SafeFlatText(
                        invocation))
            : ChainChop
                .TryBuild(
                    invocation)
                ?? BuildSimple(
                    invocation);

    private static DocConcat BuildSimple(
        InvocationExpressionSyntax invocation)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        invocation
                            .Expression),
                ArgumentListVisitor
                    .Build(
                        invocation
                            .ArgumentList),
            ]);

    /// <summary>
    /// Returns true for <c>nameof(x)</c>, the keyword-shaped operator Roslyn parses as an
    /// invocation. It is an atom (spec § 3): never chopped and never a reason for an
    /// outer list to wrap.
    /// </summary>
    internal static bool IsCompileTimeOperator(
        InvocationExpressionSyntax invocation)
        => invocation
            .Expression is IdentifierNameSyntax
        {
            Identifier.Text: "nameof"
        };
}
