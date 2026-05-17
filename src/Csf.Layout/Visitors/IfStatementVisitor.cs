using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an <see cref="IfStatementSyntax"/>. Spec § 4.3 (compound
/// <c>&amp;&amp;</c>/<c>||</c> conditions chop_always with operator at line start —
/// implemented in <see cref="ConditionDoc"/>, shared with <see cref="LoopStatementVisitor"/>),
/// § 4.5 (Allman braces around if/else bodies), § 4.8 (blank line before block
/// statements — implemented in <see cref="BlockVisitor"/>'s boundary predicate, not
/// here, since the separator is emitted at the block level).
/// </summary>
/// <remarks>
/// A bare-body if (<c>if (x) DoIt();</c>) is a SYNTAX rewrite — adding braces
/// changes the syntax tree and breaks the spec § 8 round-trip equivalence check.
/// Per the Plan 2 / Plan 3 split (mirrored by <see cref="MethodBodyDoc"/>'s rejection
/// of expression bodies), Plan 2 throws on bare-body ifs and the Plan 3 rewriter
/// will convert them to <c>{ stmt; }</c> upstream of layout. Roslyn's
/// <see cref="ElseClauseSyntax"/> models <c>else if</c> as <c>else</c> whose
/// <c>Statement</c> is itself an <see cref="IfStatementSyntax"/>; that case is
/// detected and rendered as a flowing <c>else if (cond)</c> chain rather than
/// nested-and-braced.
/// </remarks>
internal static class IfStatementVisitor
{
    public static Doc Build(
        IfStatementSyntax @if)
    {
        var docList = new List<Doc>(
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
        // `if (cond)` — the `(` clings to `if`; for compound conditions the first
        // operand sits on this same line and the chops happen inside the parens.
        => new DocConcat(
            [
                new DocText(
                    "if "),
                ConditionDoc.Build(
                    @if
                        .Condition)]);

    private static Doc BuildBody(
        StatementSyntax body)
    {
        // Allman: hard line, then `{ ... }` with body at +1 indent. BlockVisitor.Build
        // already emits the leading hard line. Bare-body ifs are deferred to Plan 3
        // (see class remarks) — the syntax rewrite would break the round-trip check.
        if (body is not BlockSyntax block)
        {
            throw new NotImplementedException(
                $"bare-body if/else (no braces) requires a syntax rewrite to add braces per spec § 4.5; the rewriter is Plan 3 scope");
        }

        return BlockVisitor.Build(
            block);
    }

    private static void AppendElseClause(
        List<Doc> docList,
        IfStatementSyntax @if)
    {
        if (@if
                .Else is null)
        {
            return;
        }

        // A comment stranded above `else` may be parked either in the if-body's
        // close-brace TRAILING trivia (`} /* fallback */ else`) or in the `else`
        // keyword's LEADING trivia (`}\n// note\nelse`). Route both onto their own
        // line(s) above the `else` keyword so they survive the round-trip.
        docList
            .Add(
                CommentVisitor.BuildPreceding(
                @if
                    .Statement
                    .GetLastToken()));

        docList
            .Add(
                CommentVisitor.BuildLeadingAsPreceding(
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
        // `else if (...)` — the inner IfStatementSyntax is emitted directly after the
        // `else ` keyword, which keeps the chain visually flat (no extra braces).
        if (@else
                .Statement is IfStatementSyntax nestedIf)
        {
            return new DocConcat(
                [
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "else "),
                    Build(
                        nestedIf),]);
        }

        // Plain `else { ... }` — Allman: `else` on its own line above the body.
        return new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "else"),
                BuildBody(
                    @else
                        .Statement),]);
    }
}
