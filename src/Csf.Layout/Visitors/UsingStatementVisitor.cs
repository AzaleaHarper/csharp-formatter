using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <c>using (resource) { body }</c> statement: Allman braces around the
/// body, and a <c>using (a) using (b)</c> chain kept as a chain (spec § 5).
/// </summary>
/// <remarks>
/// Roslyn models the chain as an outer using whose <c>Statement</c> is the inner one; it is
/// rendered as a flat run of headers rather than nested braces. A bare body reaches here only
/// when it straddles a conditional directive
/// (<see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> braces every other one), and
/// <see cref="EmbeddedStatementDoc"/> renders it bare.
/// </remarks>
internal static class UsingStatementVisitor
{
    public static Doc Build(
        UsingStatementSyntax @using)
        => new DocConcat(
            [
                BuildHeader(
                    @using),
                BuildBracedBody(
                    @using.Statement),
            ]);

    // Built from parts: rendering the statement with an empty body and cutting at the first
    // `{` would cut inside a `{` the header holds (an interpolated string's, an initializer's,
    // a block lambda's). The resource lays out as a header declaration or a header expression
    // does (spec § 3).
    private static DocConcat BuildHeader(
        UsingStatementSyntax @using)
    {
        var keyword
            = @using
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
            ? "await using"
            : "using";

        var resource
            = @using switch
            {

                {
                    Declaration: { } declaration,
                } => HeaderDeclarationDoc.AfterOpenParenthesis(
                    declaration),

                {
                    Expression: { } expression,
                } => ConditionDoc.Content(
                    expression),
                _ => DocEmpty.Instance,
            };

        return new DocConcat(
            [
                new DocText(
                    $"{keyword} ("),
                resource,
                new DocText(
                    ")"),
            ]);
    }

    private static Doc BuildBracedBody(
        StatementSyntax body)
    {
        if (body is UsingStatementSyntax chainedUsing)
        {
            return new DocConcat(
                [
                    DocLine.Hard,
                    Build(
                        chainedUsing),
                ]);
        }

        return EmbeddedStatementDoc.Build(
            body);
    }
}
