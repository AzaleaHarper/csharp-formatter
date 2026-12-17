using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a deconstructing <c>foreach ((var a, var b) in pairs)</c>,
/// whose loop variable is an expression rather than a typed identifier.
/// </summary>
internal static class ForEachVariableStatementVisitor
{
    public static Doc Build(
        ForEachVariableStatementSyntax statement)
    {
        var await
            = statement
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
                ? "await "
                : "";

        var variable
            = statement
                .Variable
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString();

        // The deconstruction stays inline (spec § 3, exception 4); the source after `in` lays
        // out as any header expression does.
        return new DocConcat(
            [
                new DocText(
                    $"{await}foreach ({variable} in "),
                ConditionDoc
                    .Content(
                        statement
                            .Expression),
                new DocText(
                    ")"),
                LoopStatementVisitor
                    .BuildBracedBody(
                        statement
                            .Statement),
            ]);
    }
}
