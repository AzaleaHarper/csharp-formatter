using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// An anonymous method, <c>delegate (x) { … }</c>. Its header (<c>async</c>, <c>delegate</c>,
/// the parameter list when written) stays as text; its block renders as a function body
/// does: an empty body collapses to <c>delegate { }</c> on the header's line, a populated one
/// keeps the Allman shape it had, the brace pair at the header line's indent. Left to
/// the normalized-text fallback it came out as <c>delegate</c>, <c>{</c> and <c>}</c> on three
/// lines (audit L4, 2026-12-13).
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

        // The body as a function body: an empty one collapses onto the header's line, with
        // an inline comment kept between the braces; a populated one is Allman.
        return new DocConcat(
            [
                header,
                BlockVisitor
                    .BuildFunctionBody(
                        anonymousMethod.Block),
            ]);
    }

    // `async delegate (int x)`: the modifiers, the keyword and the parameter list as written,
    // each separated by one space.
    private static string HeaderText(
        AnonymousMethodExpressionSyntax anonymousMethod)
    {
        var modifiers
            = anonymousMethod
                .Modifiers
                .Select(modifier => modifier.Text);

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
