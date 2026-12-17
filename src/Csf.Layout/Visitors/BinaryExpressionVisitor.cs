using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a binary expression (spec § 3, § 9): a pair, two atoms joined by one
/// operator, whichever operator, is written whole; any other chain breaks, one operand per
/// line with the operator first, at the statement's continuation level, in every position.
/// A type test (<c>is T</c>, <c>as T</c>) follows its operand's last line instead.
/// </summary>
/// <remarks>
/// A run of the same operator flattens to one operand list so every operator of the run
/// sits at the same column; a differing operator ends the run. The first operand shares
/// the chain's level, so a chain of chains in it flattens; a later operand starts on an
/// operator line and steps its own continuation from there (spec § 3).
/// </remarks>
internal static class BinaryExpressionVisitor
{
    /// <summary>
    /// True when the chain takes the broken form and so ends with its last operand on a
    /// line of its own: a chain that is not a pair, or one holding a comment only that form
    /// places. A type test ends with its type after the operand's last line instead.
    /// </summary>
    public static bool Breaks(
        BinaryExpressionSyntax binary)
        => HoldsACommentOnlyTheBrokenFormPlaces(
            binary)
        || !IsTypeTest(
            binary)
            && !Pairs.IsPair(
                binary);

    public static Doc Build(
        BinaryExpressionSyntax binary)
        => Build(
            binary,
            continuationIndent: 1);

    /// <param name="continuationIndent">
    /// The indent of the operator lines, in levels from the line the chain starts on
    /// (<see cref="ExpressionVisitor.Build(ExpressionSyntax, int)"/>).
    /// </param>
    public static Doc Build(
        BinaryExpressionSyntax binary,
        int continuationIndent)
    {
        // Roslyn parses `value is int[] [1, 2, ..]` as an `is` with an array-type right
        // operand; the list pattern's elements chop as any list's do.
        if (binary is
            {
                RawKind: (int)SyntaxKind.IsExpression,
                Right: ArrayTypeSyntax arrayType,
            }
            && ArrayTypeListPatternVisitor.IsArrayTypeListPattern(
                arrayType))
        {
            return new DocConcat(
                [
                    ExpressionVisitor.Build(
                        binary.Left),
                    new DocText(
                        " is "),
                    ArrayTypeListPatternVisitor.Build(
                        arrayType),
                ]);
        }

        if (HoldsACommentOnlyTheBrokenFormPlaces(
            binary))
        {
            return BuildBroken(
                binary,
                continuationIndent);
        }

        if (IsTypeTest(
            binary))
        {
            return BuildTypeTest(
                binary,
                continuationIndent);
        }

        return Pairs.IsPair(
            binary)
            ? BuildPair(
                binary)
            : BuildBroken(
                binary,
                continuationIndent);
    }

    // The first operand stays on the line the chain starts on; every later operator starts a
    // line at the continuation indent.
    private static DocConcat BuildBroken(
        BinaryExpressionSyntax binary,
        int continuationIndent)
    {
        var operands
            = WrappedOperands(
                binary,
                continuationIndent);

        List<Doc> continuationLines
            = new(
                (operands.Count - 1)
                    * 4);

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

        if (LastOperandEndsItsLine(
            operands))
        {
            AppendTerminatorBreak(
                continuationLines);
        }

        return new DocConcat(
            [
                operands[0].Doc,
                operands[0].TrailingComment,
                DocIndentation.Indented(
                    continuationIndent,
                    new DocConcat(
                        continuationLines)),
            ]);
    }

    // The last operand's trailing comment is the one after the chain's own last token,
    // which its owner (see CommentVisitor.OwnsTrailingComment) prints; printed here too it
    // would come out twice.
    private static List<Operand> WrappedOperands(
        BinaryExpressionSyntax binary,
        int continuationIndent)
    {
        var operands
            = FlattenSameOperator(
                binary,
                continuationIndent);

        operands[^1]
            = operands[^1] with
            {
                EndsLine = false,
                TrailingComment = DocEmpty.Instance,
            };

        return operands;
    }

    // The first operand shares the chain's own continuation indent; a later one starts on an
    // operator line and steps from it as any expression starting a line does.
    private static List<Operand> FlattenSameOperator(
        BinaryExpressionSyntax binary,
        int continuationIndent)
        => Joints(
            binary)
            .Select(
                joint => BuildOperand(
                    joint.Operator is null
                        ? continuationIndent
                        : 1,
                    joint.Operand,
                    joint.Operator))
            .ToList();

    private static Operand BuildOperand(
        int continuationIndent,
        ExpressionSyntax expression,
        SyntaxToken? operatorToken)
        // A `//` comment after the operand ends its line, so EndsLine lets the chain force a
        // break before anything the caller appends on that line.
        => new(
            Doc: ExpressionVisitor.Build(
                expression,
                continuationIndent),
            EndsLine: CommentVisitor.HasSameLineTrailingLineComment(
                expression.GetLastToken()),
            LeadingComment: operatorToken is { } token
                ? new DocConcat(
                    [
                        CommentVisitor.BuildLeading(
                            token),
                        CommentVisitor.BuildLeading(
                            expression.GetFirstToken()),
                    ])
                : DocEmpty.Instance,
            OperatorText: operatorToken?.Text ?? "",
            TrailingComment: CommentVisitor.BuildSameLineTrailing(
                expression.GetLastToken()));

    private static DocConcat BuildOperatorLine(
        Operand operand)
        => new DocConcat(
            [
                DocLine.Hard,
                operand.LeadingComment,
                new DocText(
                    $"{operand.OperatorText} "),
                operand.Doc,
                operand.TrailingComment,
            ]);

    private static bool LastOperandEndsItsLine(
        List<Operand> operands)
        => operands[^1].EndsLine;

    // A `//` comment on the final operand would swallow whatever the caller appends on
    // the same line (`;`, `)`), so the terminator is forced onto the next line.
    private static void AppendTerminatorBreak(
        List<Doc> docList)
        => docList
            .Add(
                DocLine.Hard);

    private static bool IsTypeTest(
        BinaryExpressionSyntax binary)
        => binary
            .IsKind(
                SyntaxKind.IsExpression)
        || binary
            .IsKind(
                SyntaxKind.AsExpression);

    // The left operand breaks as it would anywhere and ` is T` follows on its last line
    // (spec § 3: a type test is a postfix on its operand). A comment or directive the laid
    // out form has no place for keeps the text (exception 7).
    private static Doc BuildTypeTest(
        BinaryExpressionSyntax binary,
        int continuationIndent)
        => CanRebuild.FromParts(
            binary)
        ? new DocConcat(
            [
                ExpressionVisitor.Build(
                    binary.Left,
                    continuationIndent),
                new DocText(
                    $" {binary.OperatorToken.Text} {NormalizedText.SafeFlatText(binary.Right)}"),
            ])
        : new DocText(
            NormalizedText.FlatText(
                binary));

    // Roslyn's NormalizeWhitespace injects a space inside a verbatim interpolated string
    // that contains an escaped quote (`@$"""{x}"` becomes `@$" ""{x}"`), so a pair holding
    // one is built operand by operand, as is a pair whose operand opens a block (the text
    // would hold the block on the line); every other pair is its normalized text, which
    // keeps a ternary or a lambda inside an atom (an interpolation hole) on the line.
    private static Doc BuildPair(
        BinaryExpressionSyntax binary)
        => ContainsCorruptingVerbatimInterpolatedString(
            binary)
        || Pairs.OpensABlock(
            binary.Left)
        || Pairs.OpensABlock(
            binary.Right)
        ? new DocConcat(
            [
                ExpressionVisitor.Build(
                    binary.Left),
                new DocText(
                    $" {binary.OperatorToken.Text} "),
                BuildRightPairOperand(
                    binary.Right),
            ])
        : new DocText(
            NormalizedText.FlatText(
                binary));

    private static bool ContainsCorruptingVerbatimInterpolatedString(
        BinaryExpressionSyntax binary)
        => binary
            .DescendantNodesAndSelf()
            .OfType<InterpolatedStringExpressionSyntax>()
            .Any(
                NormalizedText.IsCorruptingVerbatimInterpolatedString);

    // A collection expression after the operator opens `[` below the pair's line, as it
    // does after `=` (spec § 3); a block with a header (`new Order`) opens from its own doc.
    private static Doc BuildRightPairOperand(
        ExpressionSyntax right)
        => right is CollectionExpressionSyntax
        {
            Elements.Count: > 0,
        } collection
        ? CollectionExpressionVisitor.BuildBlock(
            collection)
        : ExpressionVisitor.Build(
            right);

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
                static joint => CarriesComment(
                    joint
                        .Operator!
                        .Value)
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

        foreach (var (operatorToken, operand) in Joints(
            binary)
            .Skip(
                1))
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
                token => !placed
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
            = binary.Kind();

        List<(SyntaxToken? Operator, ExpressionSyntax Operand)> joints
            = new();

        if (IsRightAssociative(
            syntaxKind))
        {
            joints
                .Add(
                    (
                        null,
                        binary.Left));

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
                            current.OperatorToken,
                            inner.Left));

                current
                    = inner;
            }

            joints
                .Add(
                    (
                        current.OperatorToken,
                        current.Right));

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
                        spine.OperatorToken,
                        spine.Right));

            expressionSyntax
                = spine.Left;
        }

        joints
            .Add(
                (
                    null,
                    expressionSyntax));

        joints.Reverse();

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
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.SingleLineCommentTrivia))
            && !inside
                .Any(
                    static trivia => trivia.IsDirective)
            && !HasCommentTheWrappedFormCannotPlace(
                binary);
    }

    /// <summary>
    /// True when the chain is written whole on one line: a pair (spec § 3) holding no comment
    /// the one-line form cannot carry.
    /// </summary>
    public static bool StaysWhole(
        BinaryExpressionSyntax binary)
        => Pairs.IsPair(
            binary)
        && !HoldsACommentOnlyTheBrokenFormPlaces(
            binary);

    // The one-line form carries no comment that ends a line or sits before an operator; the
    // broken form's per-operand splice places each of them.
    private static bool HoldsACommentOnlyTheBrokenFormPlaces(
        BinaryExpressionSyntax binary)
        => AnyOperandCarriesSameLineTrailingComment(
            binary)
        || HasCommentBeforeAnOperator(
            binary)
        || HoldsALineCommentTheWrappedFormPlaces(
            binary);

    // A `//` comment after an operand would swallow the rest of a one-line chain. The last
    // operand's comment is not one of them: it follows the chain's own last token, and its
    // owner prints it after the chain whichever form the chain takes (see WrappedOperands).
    private static bool AnyOperandCarriesSameLineTrailingComment(
        BinaryExpressionSyntax binary)
    {
        var syntaxKind
            = binary.Kind();

        ExpressionSyntax expression
            = binary;

        while (expression is BinaryExpressionSyntax inner
            && inner
                .IsKind(
                    syntaxKind))
        {
            if (inner != binary
                && CommentVisitor.HasSameLineTrailingComment(
                    inner
                        .Right
                        .GetLastToken()))
            {
                return true;
            }

            expression
                = inner.Left;
        }

        return CommentVisitor.HasSameLineTrailingComment(
            expression.GetLastToken());
    }

    private readonly record struct Operand(
        Doc Doc,
        bool EndsLine,
        Doc LeadingComment,
        string OperatorText,
        Doc TrailingComment);
}
