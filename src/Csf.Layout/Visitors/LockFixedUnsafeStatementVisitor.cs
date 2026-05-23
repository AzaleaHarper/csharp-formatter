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
                @fixed
                    .Statement,
                @fixed),
            LockStatementSyntax @lock => BuildHeaderedBody(
                @lock
                    .Statement,
                @lock),
            UnsafeStatementSyntax @unsafe => BuildUnsafe(
                @unsafe),
            _ => throw new ArgumentException($"LockFixedUnsafeStatementVisitor does not handle {statement.GetType().Name}", nameof(statement)),
        };

    private static DocConcat BuildHeaderedBody(
        StatementSyntax body,
        StatementSyntax statement)
        // `lock (expr)` / `fixed (T* p = ...)` — header rendered inline, then Allman
        // braced body. Sharing the implementation is safe because the header-text
        // helper strips the body via WithStatement(emptyBlock) — it does not care
        // which statement kind it sees.
        => new DocConcat(
            [
                new DocText(
                    HeaderText(
                        statement)),
                BuildBracedBody(
                    body)
            ]);

    private static string HeaderText(
        StatementSyntax statement)
    {
        // Strip the body, then NormalizeWhitespace the header. Same trick as
        // LoopStatementVisitor.HeaderText — replacing the body with an empty block
        // isolates the header text without slicing through canonicalized body
        // content.
        var blockSyntax
            = SyntaxFactory.Block();

        var statementSyntax
            = statement switch
            {
                FixedStatementSyntax @fixed => (StatementSyntax)@fixed
                    .WithStatement(
                        blockSyntax),
                LockStatementSyntax @lock =>
                    @lock
                        .WithStatement(
                            blockSyntax),
                _ => throw new ArgumentException($"HeaderText does not handle {statement.GetType().Name}", nameof(statement)),
            };

        var fullText
            = statementSyntax
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

        var braceIndex
            = fullText
                .IndexOf(
                    '{');

        return fullText[..braceIndex]
            .TrimEnd();
    }

    private static Doc BuildBracedBody(
        StatementSyntax body)
    {
        // Normally braced upstream; a bare body survives only when it straddles a
        // conditional directive, which EmbeddedStatementDoc renders bare.
        return EmbeddedStatementDoc.Build(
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
                BlockVisitor.Build(
                    @unsafe
                        .Block)
            ]);

    /// <summary>
    /// True for the three statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 4.8 blank-line-before-block).
    /// </summary>
    public static bool IsLockFixedUnsafe(
        StatementSyntax statement)
        => statement is FixedStatementSyntax or LockStatementSyntax or UnsafeStatementSyntax;
}
