using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
        // `await foreach` keeps its `await`: the header used to drop it, and the round-trip
        // check refused the file.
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

        var collection
            = NormalizedText
                .SafeNormalizedText(
                    statement.Expression);

        return new DocConcat(
            [
                // The collection stays on the header's line while the line fits, and otherwise
                // breaks as a foreach collection does (wrap to 80).
                FlatWhileItFits
                    .Build(
                        statement.Expression,
                        new DocConcat(
                            [
                                new DocText(
                                    $"{await}foreach ({variable} in {collection}"),
                                CommentVisitor
                                    .OwnedTrailingComment(
                                        statement.Expression),
                                new DocText(
                                    ")"),
                            ]),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        $"{await}foreach ({variable} in "),
                                    new DocIndent(
                                        1,
                                        ExpressionVisitor
                                            .BuildBodyLevelInline(
                                                statement.Expression)),
                                    new DocText(
                                        ")")
                                ])),
                LoopStatementVisitor
                    .BuildBracedBody(
                        statement.Statement),
            ]);
    }
}
