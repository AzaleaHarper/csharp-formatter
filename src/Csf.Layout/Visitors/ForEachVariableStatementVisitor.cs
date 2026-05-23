using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="ForEachVariableStatementSyntax"/> — the
/// tuple-deconstructing foreach: <c>foreach ((var a, var b) in pairs)</c>. The
/// loop variable is an arbitrary <see cref="ExpressionSyntax"/> (a tuple or
/// declaration expression) rather than the typed identifier of the ordinary
/// <see cref="ForEachStatementSyntax"/>. Plan 4 / Task 7.
/// </summary>
internal static class ForEachVariableStatementVisitor
{
    public static Doc Build(
        ForEachVariableStatementSyntax statement)
    {
        var variable
            = statement
                .Variable
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString();

        var collection
            = statement
                .Expression
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString();

        return new DocConcat(
            [
                new DocText(
                    $"foreach ({variable} in {collection})"),
                LoopStatementVisitor.BuildBracedBody(
                    statement
                        .Statement),
            ]);
    }
}
