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
///     {
///         X = 1,
///         Y = 2
///     };
/// </code>
/// where the <c>{</c> sits one indent below the surrounding statement and the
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
    public static Doc Build(InitializerExpressionSyntax initializer)
    {
        if (initializer.Expressions.Count == 0)
        {
            return BuildEmpty();
        }
        return BuildPopulated(initializer);
    }

    private static DocConcat BuildEmpty()
        // Empty: ` { }` — single space before the open brace, single space
        // between the braces. Inline; no chop. Caller already has its own
        // separator (the `new Type` text), so we add the leading space here.
        => new DocConcat([new DocText(" { }")]);

    private static DocConcat BuildPopulated(InitializerExpressionSyntax initializer)
    {
        // Shape: `\n    {\n        elem1,\n        elem2\n    }`. The whole
        // brace block sits at +1 indent relative to the caller; elements at
        // +1 inside that. The trailing comma after the last element is a
        // Plan 3 rewrite (see remarks); Plan 2 preserves the author's choice
        // by emitting `,` between elements but not after the last one.
        var elementDocs = initializer.Expressions.Select(e => ExpressionVisitor.Build(e)).ToList();
        var hasTrailingComma = HasAuthoredTrailingComma(initializer);
        return new DocConcat(
            [
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(LineMode.Hard),
                            new DocText("{"),
                            new DocIndent(1, BuildElementList(elementDocs, hasTrailingComma)),
                            new DocLine(LineMode.Hard),
                            new DocText("}"),
                        ])),
            ]);
    }

    private static bool HasAuthoredTrailingComma(InitializerExpressionSyntax initializer)
        // Roslyn's SeparatedSyntaxList exposes one fewer separator than items
        // when there's no trailing comma; equal counts mean the author wrote
        // `{ a, b, }`. We preserve that distinction so the round-trip check
        // sees the same syntax tree shape it parsed from.
        => initializer.Expressions.GetSeparators().Count() == initializer.Expressions.Count;

    private static DocConcat BuildElementList(List<Doc> elementDocs, bool hasTrailingComma)
    {
        var docList = new List<Doc>(elementDocs.Count * 3);
        for (var index = 0; index < elementDocs.Count; index++)
        {
            var isLast = index == elementDocs.Count - 1;
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(elementDocs[index]);
            if (!isLast || hasTrailingComma)
            {
                docList.Add(new DocText(","));
            }
        }
        return new DocConcat(docList);
    }
}
