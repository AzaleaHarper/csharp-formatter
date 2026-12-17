using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an <c>if</c>/<c>else</c> chain: Allman braces around each body
/// (spec § 5) and the compound-condition chop shared with loops via <see cref="ConditionDoc"/>
/// (spec § 3).
/// </summary>
/// <remarks>
/// Roslyn models <c>else if</c> as an <see cref="ElseClauseSyntax"/> whose <c>Statement</c> is
/// itself an <see cref="IfStatementSyntax"/>; it is rendered as a flat <c>else if</c> chain rather
/// than nested braces. A bare body reaches here only when it straddles a conditional directive
/// (<see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> braces every other one), and
/// <see cref="EmbeddedStatementDoc"/> renders it bare.
/// </remarks>
internal static class IfStatementVisitor
{
    public static Doc Build(
        IfStatementSyntax @if)
    {
        List<Doc> docList
            = new(
                4)
            {
                BuildHeader(
                    @if),
                BuildBody(
                    @if
                        .Statement),
            };

        AppendElseClause(
            docList,
            @if);

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildHeader(
        IfStatementSyntax @if)
        => new DocConcat(
            [
                new DocText(
                    "if "),
                ConditionDoc
                    .Build(
                        @if
                            .OpenParenToken,
                        @if
                            .Condition)
            ]);

    private static void AppendElseClause(
        List<Doc> docList,
        IfStatementSyntax @if)
    {
        if (@if
                .Else is null)
        {
            return;
        }

        // A comment above `else` sits either in the if-body's close-brace trailing trivia
        // or in the `else` keyword's leading trivia; both must be routed above `else` or
        // they are lost.
        docList
            .Add(
                CommentVisitor
                    .BuildPreceding(
                        @if
                            .Statement
                            .GetLastToken()));

        docList
            .Add(
                CommentVisitor
                    .BuildLeadingAsPreceding(
                        @if
                            .Else
                            .ElseKeyword));

        docList
            .Add(
                BuildElseClause(
                    @if
                        .Else));
    }

    private static DocConcat BuildElseClause(
        ElseClauseSyntax @else)
    {
        if (@else
                .Statement is IfStatementSyntax nestedIf)
        {
            return new DocConcat(
                [
                    DocLine.Hard,
                    new DocText(
                        "else "),
                    Build(
                        nestedIf),
                ]);
        }

        return new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "else"),
                BuildBody(
                    @else
                        .Statement),
            ]);
    }

    private static Doc BuildBody(
        StatementSyntax body)
        => EmbeddedStatementDoc
            .Build(
                body);
}
