using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the three "header + braced body" statement kinds that share an
/// identical layout shape: <see cref="FixedStatementSyntax"/>,
/// <see cref="LockStatementSyntax"/>, and <see cref="UnsafeStatementSyntax"/>. Spec
/// § 4.5 (Allman braces around the body).
/// </summary>
/// <remarks>
/// All three render their header text via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>
/// followed by an Allman-braced body — they only differ in what the header looks
/// like (<c>fixed (T* p = ...)</c>, <c>lock (expr)</c>, plain <c>unsafe</c> with no
/// parenthesized header). Co-locating them in one visitor avoids three near-identical
/// files that would each be ~30 lines.
/// <para>
/// A bare-body <c>fixed</c>/<c>lock</c> is braced upstream by
/// <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/>; a body straddling a
/// conditional directive survives bare and is rendered by
/// <see cref="EmbeddedStatementDoc"/>. <see cref="UnsafeStatementSyntax"/> always
/// carries a <see cref="BlockSyntax"/> body per the language spec, so it has no
/// bare-body case.
/// </para>
/// </remarks>
internal static class LockFixedUnsafeStatementVisitor
{
    public static Doc Build(
        StatementSyntax statement)
        => statement switch
        {
            FixedStatementSyntax @fixed => BuildHeaderedBody(
                @fixed.Statement,
                @fixed),
            LockStatementSyntax @lock => BuildHeaderedBody(
                @lock.Statement,
                @lock),
            UnsafeStatementSyntax @unsafe => BuildUnsafe(
                @unsafe),
            _ =>
                throw new ArgumentException(
                    $"LockFixedUnsafeStatementVisitor does not handle {statement.GetType().Name}",
                    nameof(statement)),
        };

    private static DocConcat BuildHeaderedBody(
        StatementSyntax body,
        StatementSyntax statement)
        // `lock (expr)` / `fixed (T* p = ...)` — header rendered inline, then Allman
        // braced body. HeaderText builds each kind's header from its own parts.
        => new DocConcat(
            [
                HeaderDoc(
                    statement),
                BuildBracedBody(
                    body)
            ]);

    /// <summary>
    /// The header: a lock's expression stays on its line while the line fits, and otherwise
    /// breaks as a foreach collection does (wrap to 80).
    /// </summary>
    private static Doc HeaderDoc(
        StatementSyntax statement)
        => statement is LockStatementSyntax @lock
            ? FlatWhileItFits
                .Build(
                    @lock.Expression,
                    new DocConcat(
                        [
                            new DocText(
                                $"lock ({NormalizedText.SafeNormalizedText(@lock.Expression).Trim()}"),
                            CommentVisitor
                                .OwnedTrailingComment(
                                    @lock.Expression),
                            new DocText(
                                ")"),
                        ]),
                    () =>
                        new DocConcat(
                            [
                                new DocText(
                                    "lock ("),
                                new DocIndent(
                                    1,
                                    ExpressionVisitor
                                        .BuildBodyLevelInline(
                                            @lock.Expression)),
                                new DocText(
                                    ")")
                            ]))
            : statement is FixedStatementSyntax
            {
                Declaration.Variables: [
                    ..,

                    {
                        Initializer.Value: var lastValue
                    }
                ]
            }
                ? new DocConcat(
                    [
                        new DocText(
                            HeaderText(
                                statement)[..^1]),
                        CommentVisitor
                            .OwnedTrailingComment(
                                lastValue),
                        new DocText(
                            ")"),
                    ])
                : new DocText(
                    HeaderText(
                        statement));

    private static string HeaderText(
        StatementSyntax statement)
        // Built from its parts. Rendering the statement with an empty body and cutting the
        // text at its first `{` cut inside any `{` the header held (an interpolated string's,
        // an initializer's), and the round-trip check refused the file.
        => statement switch
        {
            FixedStatementSyntax @fixed =>
                $"fixed ({NormalizedText.SafeNormalizedText(@fixed.Declaration).Trim()})",
            LockStatementSyntax @lock =>
                $"lock ({NormalizedText.SafeNormalizedText(@lock.Expression).Trim()})",
            _ =>
                throw new ArgumentException(
                    $"HeaderText does not handle {statement.GetType().Name}",
                    nameof(statement)),
        };

    private static Doc BuildBracedBody(
        StatementSyntax body)
    {
        // Normally braced upstream; a bare body survives only when it straddles a
        // conditional directive, which EmbeddedStatementDoc renders bare.
        return EmbeddedStatementDoc
            .Build(
                body);
    }

    private static DocConcat BuildUnsafe(
        UnsafeStatementSyntax @unsafe)
        // `unsafe { body }` — no parenthesized header. Block is not optional per the
        // language, so no bare-body case.
        => new DocConcat(
            [
                new DocText(
                    "unsafe"),
                BlockVisitor
                    .Build(
                        @unsafe.Block)
            ]);

    /// <summary>
    /// True for the three statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 4.8 blank-line-before-block).
    /// </summary>
    public static bool IsLockFixedUnsafe(
        StatementSyntax statement)
        => statement is FixedStatementSyntax
            or LockStatementSyntax
            or UnsafeStatementSyntax;
}
