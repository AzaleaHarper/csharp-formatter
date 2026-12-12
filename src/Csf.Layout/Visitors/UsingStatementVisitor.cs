using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the using-BLOCK form (<see cref="UsingStatementSyntax"/>) —
/// <c>using (resource) { body }</c> and <c>await using (resource) { body }</c>.
/// Spec § 4.5 (Allman braces around the body).
/// </summary>
/// <remarks>
/// A chained <c>using (a) using (b) { ... }</c> is modelled by Roslyn as an outer
/// using whose <c>Statement</c> is itself a <see cref="UsingStatementSyntax"/>; that
/// case renders as a flowing <c>using (...)</c> chain — each header on its own line —
/// rather than nested-and-braced, mirroring <see cref="IfStatementVisitor"/>'s
/// <c>else if</c> handling. A non-block, non-using body is a bare-body using and is
/// braced upstream by <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/>.
/// </remarks>
/// <remarks>
/// The using-DECLARATION form (<c>using var x = GetIt();</c>) is a
/// <see cref="LocalDeclarationStatementSyntax"/> with the using keyword on the
/// declaration, NOT a <see cref="UsingStatementSyntax"/>; it is already handled by
/// <see cref="LocalDeclarationVisitor"/> via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>.
/// This visitor only handles the parenthesized statement form.
/// </remarks>
internal static class UsingStatementVisitor
{
    public static Doc Build(
        UsingStatementSyntax @using)
        => new DocConcat(
            [
                new DocText(
                    BuildHeader(
                        @using)),
                BuildBracedBody(
                    @using.Statement)
            ]);

    private static string BuildHeader(
        UsingStatementSyntax @using)
    {
        // Built from its parts, as the foreach header is (LoopStatementVisitor). Rendering
        // the statement with an empty body and cutting the text at its first `{` cut inside
        // any `{` the header held, an interpolated string's, an initializer's or a block
        // lambda's, and the round-trip check refused the file.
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
                    .SafeNormalizedText(
                        resource)
                    .Trim();

        return $"{keyword} ({resourceText})";
    }

    private static Doc BuildBracedBody(
        StatementSyntax body)
    {
        // A chained `using (a) using (b) { ... }` — the body is the inner using.
        // Render it directly after a hard line so the headers flow as a flat chain.
        if (body is UsingStatementSyntax chainedUsing)
        {
            return new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    Build(
                        chainedUsing)
                ]);
        }

        // Normally braced upstream; a bare body survives only when it straddles a
        // conditional directive, which EmbeddedStatementDoc renders bare.
        return EmbeddedStatementDoc
            .Build(
                body);
    }
}
