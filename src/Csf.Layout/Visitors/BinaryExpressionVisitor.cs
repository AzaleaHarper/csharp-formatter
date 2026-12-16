using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a binary expression: <c>left op right</c> for any of the binary
/// operators (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>, <c>%</c>, <c>==</c>, <c>!=</c>,
/// <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c>, <c>&gt;=</c>, <c>&amp;&amp;</c>, <c>||</c>,
/// <c>&amp;</c>, <c>|</c>, <c>^</c>, <c>&lt;&lt;</c>, <c>&gt;&gt;</c>, <c>??</c>).
/// </summary>
/// <remarks>
/// Plan 4 / Task 24b — expression wrapping. A binary expression with 2+ operands
/// ALWAYS wraps: each operand renders on its own line at a flat one-level (+4) indent,
/// the operator at the START of every continuation line. The first operand sits on
/// its own line too, so a body-level caller (<c>return</c>, expression body, condition)
/// can emit its keyword on the line above and let the binary supply the break. Every
/// continuation indent is a whole multiple of 4 — no operator-alignment half-step.
/// <para>
/// <see cref="Build"/> is the wrapping form. <see cref="BuildInline"/> renders the
/// expression flat on a single line — used when a binary appears inside an inline
/// lambda body, where rule 1's wrapping is suppressed (Plan 4 Task 24b rule 3).
/// </para>
/// Sequences of the SAME operator (<c>a + b + c</c>) flatten to a single operand list
/// so every operator aligns at the same column. Mixed operators are not flattened
/// across the operator boundary. Recursion into operands uses <see cref="ExpressionVisitor"/>.
/// </remarks>
internal static class BinaryExpressionVisitor
{
    /// <summary>
    /// Wrapping form: 2+ operands render one per line with the operator at line start,
    /// every continuation line at a flat one-level (+4) indent. A single-operand
    /// "binary" (never produced by Roslyn) would fall through to the flat form.
    /// </summary>
    public static Doc Build(
        BinaryExpressionSyntax binary)
    {
        var operands
            = WrappedOperands(
                binary);

        return new DocIndent(
            1,
            new DocConcat(
                BuildWrappedDocs(
                    operands)));
    }

    private static List<Doc> BuildWrappedDocs(
        List<Operand> operands)
    {
        // Wrapped inside a DocIndent(1) by the caller: every line lands at a flat
        // one-level (+4) indent. First operand: hard break then the operand. Each
        // subsequent operand: hard break, operator at line start, then the operand.
        // A block comment in an operand's trailing trivia is spliced inline
        // immediately after that operand.
        List<Doc> docList
            = new(
                operands.Count * 4)
            {
                new DocLine(
                    LineMode.Hard),
                operands[0]
                    .Doc,
                operands[0]
                    .TrailingComment,
            };

        for (
            var index = 1;
            index < operands.Count;
            index++)
        {
            docList
                .Add(
                    BuildOperatorLine(
                        operands[index]));
        }

        if (LastOperandEndsItsLine(operands))
        {
            AppendTerminatorBreak(
                docList);
        }

        return docList;
    }

    private static DocConcat BuildOperatorLine(
        Operand operand)
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                operand
                    .LeadingComment,
                new DocText(
                    $"{operand
                        .OperatorText} "),
                operand
                    .Doc,
                operand
                    .TrailingComment,
            ]);

    /// <summary>
    /// Body-level form (Plan 4 Task 24f gap 1): the binary is the right-hand side of an
    /// <c>=&gt;</c> / <c>=</c> / <c>return</c>. The FIRST operand renders inline — the
    /// caller emits its keyword text (<c>"return "</c> / <c>"=&gt; "</c> / <c>"= "</c>)
    /// and then this Doc, so the keyword and first operand share a line — and only the
    /// 2nd-and-later operators wrap below. Each continuation operator line sits a flat
    /// one-level (+4) indent past the keyword line, with the operator at line start, so
    /// every continuation indent is a whole multiple of 4.
    /// </summary>
    public static Doc BuildBodyLevelInline(
        BinaryExpressionSyntax binary)
    {
        var operands
            = WrappedOperands(
                binary);

        List<Doc> continuationLines
            = new(
                (operands.Count - 1) * 4);

        for (
            var index = 1;
            index < operands.Count;
            index++)
        {
            continuationLines
                .Add(
                    BuildBodyLevelOperatorLine(
                        operands[index]));
        }

        if (LastOperandEndsItsLine(operands))
        {
            AppendTerminatorBreak(
                continuationLines);
        }

        return new DocConcat(
            [
                operands[0]
                    .Doc,
                operands[0]
                    .TrailingComment,
                new DocIndent(
                    1,
                    new DocConcat(
                        continuationLines)),
            ]);
    }

    /// <summary>
    /// The operands of <paramref name="binary"/>'s same-operator chain for a wrapped form:
    /// each prints the same-line comment after it but the last, whose comment is the one
    /// after the chain's own last token. That one is printed once, by whoever owns it
    /// (<see cref="CommentVisitor.OwnsTrailingComment"/>): a caller that splices it (an
    /// argument list, an initializer, a switch arm, an enclosing binary, …), or else the
    /// expression visitors, after this whole layout. Printed here too, it came out twice
    /// whenever the chain wrapped under such a caller (its one-line form never printed it).
    /// </summary>
    private static List<Operand> WrappedOperands(
        BinaryExpressionSyntax binary)
    {
        var operands
            = FlattenSameOperator(
                binary);

        operands[^1]
            = operands[^1] with
            {
                EndsLine = false,
                TrailingComment = DocEmpty.Instance,
            };

        return operands;
    }

    private static DocConcat BuildBodyLevelOperatorLine(
        Operand operand)
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                operand
                    .LeadingComment,
                new DocText(
                    $"{operand
                        .OperatorText} "),
                operand
                    .Doc,
                operand
                    .TrailingComment,
            ]);

    private static bool LastOperandEndsItsLine(
        List<Operand> operands)
        => operands[^1]
            .EndsLine;

    // A trailing `//` comment on the FINAL operand would swallow any same-line text
    // the caller appends after the chain (`;`, `)`, …), so force the break here —
    // the terminator lands on its own continuation line instead.
    private static void AppendTerminatorBreak(
        List<Doc> docList)
        => docList
            .Add(
                new DocLine(
                    LineMode.Hard));

    /// <summary>
    /// Flat form: the whole binary expression on one line. Used inside an inline lambda
    /// body where wrapping is suppressed (rule 3). A typed list pattern
    /// (<c>value is int[] [1, 2, ..]</c>) is the one exception — Roslyn parses it as an
    /// <c>is</c>-expression with an array-type right-hand side, and the list portion
    /// chops one element per line (Plan 4 Task 24g gap 3).
    /// </summary>
    public static Doc BuildInline(
        BinaryExpressionSyntax binary)
    {
        if (binary is
            {
                RawKind: (int)SyntaxKind.IsExpression,
                Right: ArrayTypeSyntax arrayType
            }
            && ArrayTypeListPatternVisitor
                .IsArrayTypeListPattern(
                    arrayType))
        {
            return new DocConcat(
                [
                    ExpressionVisitor
                        .Build(
                            binary.Left),
                    new DocText(
                        " is "),
                    ArrayTypeListPatternVisitor
                        .Build(
                            arrayType),
                ]);
        }

        // Roslyn's NormalizeWhitespace() mis-renders a VERBATIM interpolated string whose
        // text contains an escaped quote — `@$"""{x}"` becomes `@$" ""{x}"`, injecting a
        // space INSIDE the string (issue #238). Render only that exact construct
        // structurally: each operand routes through its own visitor
        // (InterpolatedStringVisitor reproduces the text verbatim) and the operators join
        // on one flat line. The trigger is deliberately narrow — a NORMAL `$"..."` concat
        // keeps the NormalizeWhitespace path so its interpolation holes are never chopped
        // (the structural path recurses holes through ExpressionVisitor, which chops a
        // member-access chain or ternary hole); only the corrupting verbatim case diverts.
        if (ContainsCorruptingVerbatimInterpolatedString(binary))
        {
            return BuildInlineStructural(
                binary);
        }

        return FitsOrWraps(
            binary,
            new DocText(
                binary
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim()));
    }

    // The one shape NormalizeWhitespace corrupts (issue #238): a VERBATIM interpolated
    // string (`@$"` / `$@"` — StringStartToken is InterpolatedVerbatimStringStartToken)
    // whose text contains an escaped quote (`""`). A normal `$"..."` string, or a verbatim
    // string with no escaped quote, renders correctly via NormalizeWhitespace and so stays
    // on that path — keeping its interpolation holes inline. The per-string predicate is
    // shared with NormalizedText (issue #241), which sweeps the same corruption across the
    // many string-rendering leaf sites.
    private static bool ContainsCorruptingVerbatimInterpolatedString(
        BinaryExpressionSyntax binary)
        => binary
            .DescendantNodesAndSelf()
            .OfType<InterpolatedStringExpressionSyntax>()
            .Any(
                NormalizedText.IsCorruptingVerbatimInterpolatedString);

    /// <summary>
    /// Renders the same-operator chain flat — <c>operand op operand op operand</c> on one
    /// line — by recursing each operand through <see cref="ExpressionVisitor.Build"/> and
    /// joining with the operator surrounded by single spaces. Used only when the chain
    /// contains an interpolated string (see <see cref="BuildInline"/>), so a verbatim
    /// interpolated operand renders via <see cref="InterpolatedStringVisitor"/> rather than
    /// the buggy <c>NormalizeWhitespace</c> path.
    /// </summary>
    private static DocConcat BuildInlineStructural(
        BinaryExpressionSyntax binary)
    {
        var operands
            = FlattenSameOperator(
                binary);

        List<Doc> docList
            = new(
                operands.Count * 2)
            {
                operands[0]
                    .Doc,
            };

        for (
            var index = 1;
            index < operands.Count;
            index++)
        {
            docList
                .Add(
                    new DocText(
                        $" {operands[index]
                            .OperatorText} "));

            docList
                .Add(
                    operands[index].Doc);
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// The operands of <paramref name="binary"/>'s same-operator chain, in source order
    /// (see <see cref="Joints"/>), each built for the wrapped form.
    /// </summary>
    private static List<Operand> FlattenSameOperator(
        BinaryExpressionSyntax binary)
        => Joints(
            binary)
            .Select(joint => BuildOperand(joint.Operand, joint.Operator))
            .ToList();

    private static Operand BuildOperand(
        ExpressionSyntax expression,
        SyntaxToken? operatorToken)
        // A same-line comment in the operand's trailing trivia (`a /* x */ + b`,
        // `a + b // c`) is spliced inline after the operand so it survives a
        // round-trip; CommentVisitor.BuildSameLineTrailing returns DocEmpty when
        // there is none. A `//` comment terminates its line, so EndsLine lets the
        // chain force a break before any caller-appended same-line text. A comment
        // before the operator — on the operator token, or at the start of the operand
        // after it — goes on its own line(s) above the operator's line.
        => new(
            Doc: ExpressionVisitor
                .Build(
                    expression),
            EndsLine: CommentVisitor
                .HasSameLineTrailingLineComment(
                    expression.GetLastToken()),
            LeadingComment: operatorToken is { } token
                ? new DocConcat(
                    [
                        CommentVisitor
                            .BuildLeading(
                                token),
                        CommentVisitor
                            .BuildLeading(
                                expression.GetFirstToken()),
                    ])
                : DocEmpty.Instance,
            OperatorText: operatorToken?.Text ?? "",
            TrailingComment: CommentVisitor
                .BuildSameLineTrailing(
                    expression.GetLastToken()));

    /// <summary>
    /// Wrap to 80 (spec § 4.2, plan family 3): a binary csf renders on one line stays
    /// there while the line fits, and otherwise wraps as a chain of two operators always
    /// does (<see cref="BuildBodyLevelInline"/>): the first operand where it is, each
    /// operator leading a continuation line one level in. A type test (<c>is</c>, <c>as</c>)
    /// breaks inside its left operand instead (family 5; until 2026-12-12 it kept its line
    /// at any width). Kept on one line at any width: a binary holding a comment or
    /// directive, which the wrapped form would not place, one whose text spans lines (a
    /// verbatim string's line break, which no fit test passes), and one in an interpolation
    /// hole.
    /// </summary>
    private static Doc FitsOrWraps(
        BinaryExpressionSyntax binary,
        DocText flat)
    {
        if (HoldsALineCommentTheWrappedFormPlaces(binary))
        {
            return BuildBodyLevelInline(
                binary);
        }

        if (SemanticContext.InFlatInterpolationHole
            || flat
                .Value
                .Contains(
                    '\n')
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    binary))
        {
            return flat;
        }

        // A type test breaks inside its left operand, the type staying after the operator on
        // that operand's last line: `Find(` / `    key) as Node`.
        if (binary
                .IsKind(
                    SyntaxKind.IsExpression)
            || binary
                .IsKind(
                    SyntaxKind.AsExpression))
        {
            return FlatWhileItFits
                .Build(
                    binary,
                    flat,
                    () =>
                        new DocConcat(
                            [
                                ExpressionVisitor
                                    .Build(
                                        binary.Left),
                                new DocText(
                                    $" {binary.OperatorToken.Text} {NormalizedText.SafeNormalizedText(binary.Right).Trim()}")
                            ]));
        }

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: BuildBodyLevelInline(
                    binary),
                WhenFlat: flat));
    }

    /// <summary>
    /// True when a comment sits before an operator of the chain, on the operator token or
    /// at the start of the operand after it (<c>a</c> ⏎ <c>// why</c> ⏎ <c>&amp;&amp; b</c>).
    /// The wrapped form keeps such a comment on its own line(s) above that operator's
    /// line; the flat form cannot, so a chain carrying one wraps.
    /// </summary>
    public static bool HasCommentBeforeAnOperator(
        BinaryExpressionSyntax binary)
        => Joints(
            binary)
            .Skip(
                1)
            .Any(
                static joint =>
                    CarriesComment(
                        joint.Operator!.Value)
                    || CarriesComment(
                        joint
                            .Operand
                            .GetFirstToken()));

    /// <summary>
    /// True when a token inside <paramref name="binary"/> carries a leading comment that
    /// the wrapped form does not place: anywhere but on an operator token of the chain or
    /// at the start of the operand after one (<see cref="HasCommentBeforeAnOperator"/>).
    /// </summary>
    public static bool HasCommentTheWrappedFormCannotPlace(
        BinaryExpressionSyntax binary)
    {
        HashSet<SyntaxToken> placed
            = new();

        foreach (var (operatorToken, operand) in Joints(binary).Skip(1))
        {
            placed
                .Add(
                    operatorToken!.Value);

            placed
                .Add(
                    operand.GetFirstToken());
        }

        return binary
            .DescendantTokens()
            .Any(
                token =>
                    !placed
                        .Contains(
                            token)
                    && CarriesComment(
                        token));
    }

    /// <summary>
    /// The chain's operands in source order, each with the operator token before it
    /// (<see langword="null"/> for the first). <c>a + b + c</c> (parsed as
    /// <c>(a + b) + c</c>) gives <c>[a, +b, +c]</c>; <c>a + b - c</c> stops at the
    /// differing operator and gives <c>[(a + b), -c]</c>. The chain hangs off the LEFT
    /// spine for every operator except right-associative <c>??</c>, whose chain hangs
    /// off the RIGHT spine: <c>a ?? b ?? c</c> (parsed as <c>a ?? (b ?? c)</c>) gives
    /// <c>[a, ??b, ??c]</c>, and an explicitly parenthesized operand stops the descent,
    /// keeping the author's grouping.
    /// </summary>
    private static List<(SyntaxToken? Operator, ExpressionSyntax Operand)> Joints(
        BinaryExpressionSyntax binary)
    {
        var syntaxKind
            = binary
                .Kind();

        List<(SyntaxToken? Operator, ExpressionSyntax Operand)> joints
            = new();

        if (IsRightAssociative(syntaxKind))
        {
            joints
                .Add(
                    (
                        null,
                        binary
                            .Left));

            var current
                = binary;

            while (current.Right is BinaryExpressionSyntax inner
                && inner
                    .IsKind(
                        syntaxKind))
            {
                joints
                    .Add(
                        (
                            current
                                .OperatorToken,
                            inner
                                .Left));

                current
                    = inner;
            }

            joints
                .Add(
                    (
                        current
                            .OperatorToken,
                        current
                            .Right));

            return joints;
        }

        ExpressionSyntax expressionSyntax
            = binary;

        while (expressionSyntax is BinaryExpressionSyntax spine
            && spine
                .IsKind(
                    syntaxKind))
        {
            joints
                .Add(
                    (
                        spine
                            .OperatorToken,
                        spine
                            .Right));

            expressionSyntax
                = spine
                    .Left;
        }

        joints
            .Add(
                (
                    null,
                    expressionSyntax));

        joints
            .Reverse();

        return joints;
    }

    // `??` is the one right-associative operator among the binary kinds this visitor
    // handles: `a ?? b ?? c` parses as `a ?? (b ?? c)`, so a left-spine walk sees a
    // single operator and treats the whole nested chain as ONE flat operand — which
    // left `return`/assignment `??` chains un-chopped past the line limit.
    private static bool IsRightAssociative(
        SyntaxKind syntaxKind)
        => syntaxKind == SyntaxKind.CoalesceExpression;

    private static bool CarriesComment(
        SyntaxToken token)
        => token
            .LeadingTrivia
            .Any(
                CommentVisitor.IsComment);

    /// <summary>
    /// True when a <c>//</c> comment sits inside the chain where the wrapped form places it:
    /// before an operator (above that operator's line) or after an operand (at the end of its
    /// line), and no directive is inside. Such a chain never keeps its flat text: the text
    /// carries the comment's line break and the source's indentation after it, so the
    /// continuation landed wherever the source had put it (audit RF3c, 2026-12-16). A block
    /// comment keeps the flat text, which stays on one line.
    /// </summary>
    public static bool HoldsALineCommentTheWrappedFormPlaces(
        BinaryExpressionSyntax binary)
    {
        var inside
            = binary
                .DescendantTrivia(
                    binary.Span)
                .ToList();

        return inside
            .Any(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia))
            && !inside
                .Any(static trivia => trivia.IsDirective)
            && !HasCommentTheWrappedFormCannotPlace(
                binary);
    }

    private readonly record struct Operand(
        Doc Doc,
        bool EndsLine,
        Doc LeadingComment,
        string OperatorText,
        Doc TrailingComment);
}
