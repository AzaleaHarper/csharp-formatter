using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an anonymous method, <c>delegate (x) { … }</c>: the header stays
/// as written and the block renders as a function body (spec § 5).
/// </summary>
internal static class AnonymousMethodVisitor
{
    public static Doc Build(
        AnonymousMethodExpressionSyntax anonymousMethod)
    {
        DocText header
            = new(
                HeaderText(
                    anonymousMethod));

        return new DocConcat(
            [
                header,
                BlockVisitor
                    .BuildFunctionBody(
                        anonymousMethod
                            .Block),
            ]);
    }

    private static string HeaderText(
        AnonymousMethodExpressionSyntax anonymousMethod)
    {
        var modifiers
            = anonymousMethod
                .Modifiers
                .Select(
                    modifier => modifier
                        .Text);

        var keyword
            = anonymousMethod
                .DelegateKeyword
                .Text;

        var parameterList
            = anonymousMethod
                .ParameterList is { } parameters
                ? parameters
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim()
                : null;

        return string
            .Join(
                " ",
                modifiers
                    .Append(
                        keyword)
                    .Append(
                        parameterList)
                    .OfType<string>());
    }
}
