using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an anonymous method, <c>delegate (x) { … }</c>: a list of one or
/// more parameters chops as a lambda's does (spec § 10) and the block renders as a function
/// body (spec § 5).
/// </summary>
internal static class AnonymousMethodVisitor
{
    public static Doc Build(
        AnonymousMethodExpressionSyntax anonymousMethod)
        => new DocConcat(
            [
                HeaderDoc(
                    anonymousMethod),
                BlockVisitor.BuildFunctionBody(
                    anonymousMethod.Block),
            ]);

    // Inside a flat interpolation hole the list stays one line: a break there would split the
    // string the hole sits in (spec § 3, exception 8).
    private static Doc HeaderDoc(
        AnonymousMethodExpressionSyntax anonymousMethod)
        => anonymousMethod.ParameterList is
        {
            Parameters.Count: > 0,
        } parameterList
        && !SemanticContext.InFlatInterpolationHole
        ? new DocConcat(
            [
                new DocText(
                    $"{Prefix(anonymousMethod)} "),
                ParameterListVisitor.Build(
                    parameterList),
            ])
        : new DocText(
            HeaderText(
                anonymousMethod));

    private static string HeaderText(
        AnonymousMethodExpressionSyntax anonymousMethod)
        => anonymousMethod.ParameterList is { } parameterList
        ? $"{Prefix(anonymousMethod)} {NormalizedText.FlatText(parameterList)}"
        : Prefix(
            anonymousMethod);

    /// <summary>The modifiers and the <c>delegate</c> keyword, a space between each.</summary>
    private static string Prefix(
        AnonymousMethodExpressionSyntax anonymousMethod)
        => string.Join(
            " ",
            anonymousMethod
                .Modifiers
                .Select(
                    modifier => modifier.Text)
                .Append(
                    anonymousMethod
                        .DelegateKeyword
                        .Text));
}
