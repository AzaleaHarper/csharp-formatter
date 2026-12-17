using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a binary expression: a wrapped chain puts the operator at the
/// start of each continuation line, one level in (spec § 9); a <c>&amp;&amp;</c>,
/// <c>||</c> or <c>??</c> chain in statement position wraps at any width (spec § 3).
/// </summary>
/// <remarks>
/// A run of the same operator flattens to one operand list so every operator of the run
/// sits at the same column; a differing operator ends the run.
/// </remarks>
internal static class BinaryExpressionVisitor
{
    /// <summary>
    /// Wrapping form: every operand on its own line, the first included, so a caller can
    /// put its keyword on the line above and let the chain supply the break.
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
        List<Doc> docList
            = new(
                operands.Count * 4)
            {
                DocLine.Hard,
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

    /// <summary>
    /// Body-level form: the first operand shares the caller's <c>return</c>, <c>=&gt;</c>
    /// or <c>=</c> line and only the later operators wrap below it.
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
                    BuildOperatorLine(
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

    // The last operand's trailing comment is the one after the chain's own last token,
    // which its owner (see CommentVisitor.OwnsTrailingComment) prints; printed here too it
    // came out twice.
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

    private static DocConcat BuildOperatorLine(
        Operand operand)
        => new DocConcat(
            [
                DocLine.Hard,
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

    // A `//` comment on the final operand would swallow whatever the caller appends on
    // the same line (`;`, `)`), so the terminator is forced onto the next line.
    private static void AppendTerminatorBreak(
        List<Doc> docList)
        => docList
            .Add(
                DocLine.Hard);

    /// <summary>
    /// Flat form, used where wrapping is suppressed (an inline lambda body). A typed list
    /// pattern is the exception: Roslyn parses <c>value is int[] [1, 2, ..]</c> as an
    /// <c>is</c> with an array-type right operand, and its elements chop.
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

        // Roslyn's NormalizeWhitespace injects a space inside a verbatim interpolated
        // string that contains an escaped quote (`@$"""{x}"` becomes `@$" ""{x}"`). Only
        // that shape is rendered structurally: the structural path recurses into holes
        // through ExpressionVisitor, which would chop a chain or ternary hole, so a normal
        // `$"..."` concat must keep the NormalizeWhitespace path.
        if (ContainsCorruptingVerbatimInterpolatedString(binary))
        {
            return BuildInlineStructural(
                binary);
        }

        return FitsOrWraps(
            binary,
            new DocText(
                NormalizedText
                    .FlatText(
                        binary)));
    }

    private static bool ContainsCorruptingVerbatimInterpolatedString(
        BinaryExpressionSyntax binary)
        => binary
            .DescendantNodesAndSelf()
            .OfType<InterpolatedStringExpressionSyntax>()
            .Any(
                NormalizedText.IsCorruptingVerbatimInterpolatedString);

    // Each operand goes through its own visitor, so a verbatim interpolated string bypasses
    // NormalizeWhitespace.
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

    private static List<Operand> FlattenSameOperator(
        BinaryExpressionSyntax binary)
        => Joints(
            binary)
            .Select(joint => BuildOperand(joint.Operand, joint.Operator))
            .ToList();

    private static Operand BuildOperand(
        ExpressionSyntax expression,
        SyntaxToken? operatorToken)
        // A `//` comment after the operand ends its line, so EndsLine lets the chain force a
        // break before anything the caller appends on that line.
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

    // Flat while the line fits, otherwise the operators lead continuation lines (spec § 9).
    // A type test (`is`, `as`) breaks inside its left operand instead, the type staying
    // after the operator. Kept flat at any width: a chain holding a comment or directive
    // the wrapped form cannot place, one whose text spans lines (a verbatim string's break
    // passes no fit test), and one in an interpolation hole.
    private static Doc FitsOrWraps(
        BinaryExpressionSyntax binary,
        DocText flat)
    {
        if (HoldsALineCommentTheWrappedFormPlaces(binary))
        {
            return BuildBodyLevelInline(
                binary);
        }

        if (!CanRebuild
                .FromParts(
                    binary)
            || flat
                .Value
                .Contains(
                    '\n'))
        {
            return flat;
        }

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
                                    $" {binary.OperatorToken.Text} {NormalizedText.SafeFlatText(binary.Right)}")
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

    // The chain's operands in source order, each with the operator before it (null for the
    // first). A differing operator ends the chain, as does a parenthesized operand, which
    // keeps the author's grouping. The chain hangs off the left spine except for the
    // right-associative `??`, where `a ?? b ?? c` parses as `a ?? (b ?? c)`.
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

    // `??` is the one right-associative binary operator; a left-spine walk would see a
    // single operator and treat the nested chain as one operand.
    private static bool IsRightAssociative(
        SyntaxKind syntaxKind)
        => syntaxKind == SyntaxKind.CoalesceExpression;

    private static bool CarriesComment(
        SyntaxToken token)
        => token
            .LeadingTrivia
            .Any(
                CommentTrivia.IsAny);

    /// <summary>
    /// True when a <c>//</c> comment sits where the wrapped form places it (before an
    /// operator or after an operand) and no directive is inside. Such a chain never keeps
    /// its flat text: the text carries the comment's line break and the source's indentation
    /// after it. A block comment leaves the flat text on one line.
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
