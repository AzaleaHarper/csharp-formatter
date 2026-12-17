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
                    @using.Statement)
            ]);

    private static Doc BuildHeader(
        UsingStatementSyntax @using)
    {
        // Built from parts: rendering the statement with an empty body and cutting at the
        // first `{` would cut inside a `{` the header holds (an interpolated string's, an
        // initializer's, a block lambda's).
        var keyword
            = @using
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
                ? "await using"
                : "using";

        var resource
            = (SyntaxNode?)@using
                .Declaration
                ?? @using
                    .Expression;

        var resourceText
            = resource is null
                ? ""
                : NormalizedText
                    .SafeFlatText(
                        resource);

        // The comment after the resource's last token belongs to its last value and prints
        // before `)`.
        var lastValue
            = @using
                .Declaration
                ?.Variables
                .LastOrDefault()
                ?.Initializer
                ?.Value
                ?? @using
                    .Expression;

        DocConcat flat
            = new(
                [
                    new DocText(
                        $"{keyword} ({resourceText}"),
                    lastValue is null
                        ? DocEmpty.Instance
                        : CommentVisitor
                            .OwnedTrailingCommentOfText(
                                lastValue),
                    new DocText(
                        ")"),
                ]);

        var (
            head,
            value)
            = @using switch
            {

                {
                    Declaration:
                    {
                        Variables.Count: 1
                    } declaration
                } when declaration
                    .Variables[0]
                    .Initializer is { } initializer =>
                    (
                        $"{keyword} ({declaration.Type.WithoutTrivia().NormalizeSpacing().ToFullString()} {declaration.Variables[0].Identifier.Text} = ",
                        initializer
                            .Value),

                {
                    Expression: { } expression
                } => (
                    $"{keyword} (",
                    expression),
                _ => (
                    (string?)null,
                    (ExpressionSyntax?)null),
            };

        return resource is null
            || head is null
            || value is null
            ? flat
            : FlatWhileItFits
                .Build(
                    resource,
                    flat,
                    () =>
                        new DocConcat(
                            [
                                new DocText(
                                    head),
                                new DocIndent(
                                    1,
                                    ExpressionVisitor
                                        .BuildBodyLevelInline(
                                            value)),
                                new DocText(
                                    ")")
                            ]));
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
                        chainedUsing)
                ]);
        }

        return EmbeddedStatementDoc
            .Build(
                body);
    }
}
