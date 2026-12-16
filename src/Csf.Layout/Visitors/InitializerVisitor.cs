using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an <see cref="InitializerExpressionSyntax"/> — the brace-
/// delimited list that follows <c>new Type</c> in object/collection initializers
/// or appears as <c>{ … }</c> inside an array/collection literal. Spec § 4.3
/// (chop_always when ≥ 1 element; empty <c>{ }</c> stays inline). Plan 2 /
/// Task 17.
/// </summary>
/// <remarks>
/// The visitor emits a leading hard line so callers can place the brace block
/// adjacent to <c>new Type</c> on the previous line — the spec's chopped shape
/// is:
/// <code>
/// var p = new Point
/// {
///     X = 1,
///     Y = 2
/// };
/// </code>
/// where the <c>{</c> aligns with the enclosing statement (Allman braces) and the
/// elements sit one indent below the <c>{</c>. Element expressions render via
/// <see cref="ExpressionVisitor"/>, so nested invocations / nested initializers
/// chop independently.
///
/// <para>
/// Spec § 4.6 line 147 calls for a trailing comma on every multi-element list
/// (the "Add trailing comma" rewrite, spec § 4.6 line 231). That is a SYNTAX
/// REWRITE — adding a comma changes the parsed tree and would fail the spec
/// § 8 round-trip equivalence check. The plan defers that rewrite to Plan 3
/// (the Trivia &amp; Reorder rewriters / "Mega-pass 2"); Plan 2 preserves the
/// author's trailing-comma choice. Once the rewriter lands, every multi-element
/// initializer reaches this visitor with a trailing comma already present, so
/// the layout we emit (no additional trailing comma here) becomes correct
/// without any change to this file.
/// </para>
///
/// The four <see cref="InitializerExpressionSyntax"/> kinds (object, collection,
/// complex element, array) all share the same shape — they only differ in what
/// the elements look like, which is the dispatcher's problem, not ours.
/// </remarks>
internal static class InitializerVisitor
{
    public static Doc Build(
        InitializerExpressionSyntax initializer)
    {
        if (initializer.Expressions.Count == 0)
        {
            return BuildEmpty(
                initializer);
        }

        return BuildPopulated(
            initializer);
    }

    private static DocConcat BuildEmpty(
        InitializerExpressionSyntax initializer)
        // Empty: ` { }` — single space before the open brace, single space
        // between the braces. Inline; no chop. Caller already has its own
        // separator (the `new Type` text), so we add the leading space here.
        // A comment after the `{` stays between the braces (` { /* why */ }`); after a `//`
        // comment the `}` goes below, so the comment does not swallow it.
        => new DocConcat(
            [
                new DocText(
                    " {"),
                CommentVisitor
                    .TrailingCommentsBeforeCloser(
                        initializer.OpenBraceToken),
                new DocText(
                    CommentVisitor
                        .HasSameLineTrailingLineComment(
                            initializer.OpenBraceToken)
                        ? "}"
                        : " }")
            ]);

    private static DocConcat BuildPopulated(
        InitializerExpressionSyntax initializer)
    {
        // Shape: `\n{\n    elem1,\n    elem2\n}`. The brace block aligns with the
        // enclosing statement (Allman: `{` and `}` at the statement's own indent
        // level); elements sit at +1 inside the braces. The trailing comma after
        // the last element is a Plan 3 rewrite (see remarks); Plan 2 preserves the
        // author's choice by emitting `,` between elements but not after the last one.
        var hasTrailingComma
            = initializer
                .Expressions
                .HasTrailingComma();

        return new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                CommentVisitor
                    .SameLineTrailingComments(
                        initializer.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildInnerBody(
                        hasTrailingComma,
                        initializer)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);
    }

    // Element list followed by any comment stranded immediately before the close
    // brace (e.g. `,\n// TODO: more entries\n}`). Without these comments the
    // renderer drops trailing-of-initializer notes and the round-trip structural
    // check fails on any initializer that ends with a comment instead of an
    // element.
    private static DocConcat BuildInnerBody(
        bool hasTrailingComma,
        InitializerExpressionSyntax initializer)
    {
        var docConcat
            = BuildElementList(
                initializer.Expressions,
                hasTrailingComma);

        var doc
            = CommentVisitor
                .BuildLeading(
                    initializer.CloseBraceToken);

        if (doc is DocEmpty)
        {
            return docConcat;
        }

        return new DocConcat(
            [
                docConcat,
                new DocLine(
                    LineMode.Hard),
                doc,
            ]);
    }

    private static DocConcat BuildElementList(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax> expressions,
        bool hasTrailingComma)
    {
        List<Doc> docList
            = new(
                expressions.Count * 5);

        for (
            var index = 0;
            index < expressions.Count;
            index++)
        {
            var isLast
                = index
                    == expressions.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            // An own-line comment above a member (`// note\nB = 1`) is parked in the
            // member expression's leading trivia — emit it on its own line(s) above
            // the member so it survives the round-trip.
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            expressions[index]));

            docList
                .Add(
                    ExpressionVisitor
                        .Build(
                            expressions[index]));

            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }

            // Trailing same-line comments on each entry (e.g. `A = 1, // note`).
            // Roslyn parks such a comment on the SEPARATOR comma's trailing trivia,
            // not on the entry node — check the separator first, then fall back to
            // the entry's own last token (covers a comment on the final, comma-less
            // entry). Emitted after the `,` so it lands on the same line.
            docList
                .Add(
                    TrailingComment(
                        expressions,
                        index));
        }

        return new DocConcat(
            docList);
    }

    private static Doc TrailingComment(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax> expressions,
        int index)
    {
        // Both render, the entry's first: `A = 1 /* x */, // y` kept one of the two and the
        // round-trip check refused the file (audit RF3, 2026-12-13).
        if (index < expressions.SeparatorCount)
        {
            return new DocConcat(
                [
                    CommentVisitor
                        .BuildTrailing(
                            expressions[index]),
                    CommentVisitor
                        .BuildTrailing(
                            expressions
                                .GetSeparator(
                                    index)),
                ]);
        }

        return CommentVisitor
            .BuildTrailing(
                expressions[index]);
    }
}
