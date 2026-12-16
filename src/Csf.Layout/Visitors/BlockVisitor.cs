using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="BlockSyntax"/> (a brace-delimited list of statements).
/// Spec § 4.5 (Allman: <c>{</c> and <c>}</c> on their own lines), Plan 4 Task 24i
/// ("statements breathe" — one blank line between EVERY pair of consecutive statements
/// in a block body; never before the first nor after the last), § 4.9 (canonical
/// spacing inside individual statements via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>). The narrower § 4.8 rule
/// (blank only around control-transfer / block statements) still governs top-level
/// statements via <see cref="TopLevelBoundaryRequiresBlankLine"/>.
/// </summary>
/// <remarks>
/// The visitor emits a leading hard line so callers can compose the block adjacent to a
/// header (method, accessor, nested block) without inserting extra whitespace
/// themselves; the rendered shape is <c>"\n{\n    stmt1\n    stmt2\n}"</c> at the
/// caller's current indent level. Statements inside the braces are rendered at +1
/// indent.
/// <para>
/// Every statement kind has a dispatch arm: common kinds (locals, expressions, jumps,
/// if, loops, switch, try/catch/finally, using, lock, fixed, unsafe) plus the uncommon
/// kinds (<c>goto</c>, labeled, <c>checked</c>/<c>unchecked</c>, empty) routed through
/// <see cref="UncommonStatementVisitor"/>.
/// </para>
/// </remarks>
internal static class BlockVisitor
{
    /// <summary>
    /// Renders a block with a leading hard line so callers can compose it adjacent to
    /// a header (method/accessor/etc.). The shape is <c>"\n{\n…\n}"</c>.
    /// </summary>
    public static Doc Build(
        BlockSyntax block)
        // Leading trivia of OpenBraceToken holds a comment or directive written between
        // the header and its `{` (`if (ready)` / `// why` / `{`, or Visual Studio's
        // suppression shape `void M()` / `#pragma warning restore CA1822` / `{`). It keeps
        // its place above the brace, as TypeVisitor does for a type's `{`; dropped, it
        // failed the round-trip check and the whole file went unformatted.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                CommentVisitor
                    .BuildLeading(
                        block.OpenBraceToken),
                BuildBraced(
                    block)
            ]);

    /// <summary>
    /// Renders a bare statement list — no surrounding braces — at +1 indent, each
    /// statement on its own line. Used by <see cref="SwitchStatementVisitor"/> for
    /// the rare un-braceable case body (cross-section-scope switch); the caller
    /// emits the <c>case X:</c> label, this lays the statements one level beneath.
    /// </summary>
    public static Doc BuildBareStatementList(
        SyntaxList<StatementSyntax> statements)
        => new DocIndent(
            1,
            BuildStatementList(
                statements));

    /// <summary>
    /// Builds the Doc for a single statement (leading trivia, body, trailing trivia),
    /// the same way a statement inside a block is rendered. Used to render a bare
    /// (non-block) control-flow body that <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/>
    /// could not brace because it straddles a conditional <c>#if</c>/<c>#else</c>/<c>#endif</c>.
    /// </summary>
    public static Doc BuildEmbedded(
        StatementSyntax statement)
        => BuildStatement(statement);

    /// <summary>
    /// Renders a function body block (method / constructor / destructor / operator /
    /// local function). An EMPTY body collapses to <c>" { }"</c> on the same line as
    /// the header — spec § 4.5 / Plan 4 Task 24e rule 1; a populated body keeps the
    /// Allman <c>"\n{\n…\n}"</c> shape. An empty body that carries interior comments
    /// stays Allman so the comments survive on their own line.
    /// </summary>
    public static Doc BuildFunctionBody(
        BlockSyntax block)
    {
        if (IsCollapsibleEmptyBody(block))
        {
            // A comment after the `{` stays between the braces (` { /* why */ }`), as an
            // empty initializer keeps its own; it was dropped, and the round-trip check
            // refused the file (found with audit L4, 2026-12-16).
            return new DocConcat(
                [
                    new DocText(
                        " {"),
                    CommentVisitor
                        .TrailingCommentsBeforeCloser(
                            block.OpenBraceToken),
                    new DocText(
                        " }"),
                ]);
        }

        return Build(
            block);
    }

    // A header ending in a line comment (`where T : class // note`) keeps the Allman
    // shape too: an inline ` { }` after the comment would become part of it.
    private static bool IsCollapsibleEmptyBody(
        BlockSyntax block)
        => block.Statements.Count == 0
            && !CommentVisitor
                .HasLeadingCommentOrDirective(
                    block.CloseBraceToken)
            && !CommentVisitor
                .HasLeadingCommentOrDirective(
                    block.OpenBraceToken)
            && !CommentVisitor
                .HasSameLineTrailingLineComment(
                    block.OpenBraceToken)
            && !CommentVisitor
                .EndsWithLineComment(
                    block
                        .OpenBraceToken
                        .GetPreviousToken());

    /// <summary>
    /// Renders a single statement (with its own leading/trailing comments) at the
    /// caller's current indent — no braces, no surrounding lines. Used by
    /// <see cref="GlobalStatementVisitor"/> for top-level statements, which sit at
    /// column 0 of the compilation unit; every statement kind is already supported
    /// by the shared dispatch.
    /// </summary>
    public static Doc BuildTopLevelStatement(
        StatementSyntax statement)
        => BuildStatement(statement);

    /// <summary>
    /// True when a blank line must separate a top-level statement from the one before
    /// it — the same spec § 4.8 rule a block uses, exposed for the compilation-unit
    /// level where <see cref="GlobalStatementVisitor"/> emits statements one per
    /// member rather than through <see cref="BuildStatementList"/>.
    /// </summary>
    public static bool TopLevelBoundaryRequiresBlankLine(
        StatementSyntax current,
        StatementSyntax? previous)
        => BoundaryRequiresBlankLine(
            current,
            BuildStatement(
                current),
            previous,
            previous is null
                ? null
                : BuildStatement(
                    previous));

    private static bool BoundaryRequiresBlankLine(
        StatementSyntax current,
        Doc currentDoc,
        StatementSyntax? previous,
        Doc? previousDoc)
    {
        if (previous is null)
        {
            return false;
        }

        _
            = currentDoc;

        // Top-level statements (spec § 4.8): a blank line falls before / after any
        // block or jump statement, and after a multi-line local declaration or local
        // function. A simple expression statement or a single-line declaration never
        // triggers a blank. Block bodies use the stronger Task 24i rule above.
        return IsBlockOrJump(
            previous)
            || IsBlockOrJump(
                current)
            || IsMultiLineLocalDeclaration(
                previous,
                previousDoc!);
    }

    private static bool IsBlockOrJump(
        StatementSyntax statement)
        => IsBlockStatement(
            statement)
            || JumpStatementVisitor
                .IsJumpStatement(
                    statement);

    /// <summary>
    /// True for "block statements" — control-flow statements that introduce their own
    /// braced body. Used by the top-level (compilation-unit) blank-line rule; block
    /// bodies blank between every statement pair (Plan 4 Task 24i).
    /// </summary>
    private static bool IsBlockStatement(
        StatementSyntax statement)
        => statement is IfStatementSyntax
            or SwitchStatementSyntax
            or TryStatementSyntax
            or UsingStatementSyntax
            or CheckedStatementSyntax
            || LockFixedUnsafeStatementVisitor
                .IsLockFixedUnsafe(
                    statement)
            || LoopStatementVisitor
                .IsLoop(
                    statement);

    private static bool IsMultiLineLocalDeclaration(
        StatementSyntax statement,
        Doc statementDoc)
        => statement is LocalDeclarationStatementSyntax
            or LocalFunctionStatementSyntax
            && DocShape
                .IsMultiLine(
                    statementDoc);

    private static DocConcat BuildStatement(
        StatementSyntax statement)
        => new(
            [
                CommentVisitor
                    .BuildLeading(
                        statement),
                BuildStatementBody(
                    statement),
                CommentVisitor
                    .BuildTrailing(
                        statement),
            ]);

    private static Doc BuildStatementBody(
        StatementSyntax statement)
        => statement switch
        {
            BlockSyntax block => BuildBraced(
                block),
            ExpressionStatementSyntax expressionStatement =>
                BuildExpressionStatement(
                    expressionStatement),
            IfStatementSyntax @if =>
                IfStatementVisitor
                    .Build(
                        @if),
            LocalDeclarationStatementSyntax local =>
                LocalDeclarationVisitor
                    .Build(
                        local),
            LocalFunctionStatementSyntax localFunction =>
                LocalFunctionVisitor
                    .Build(
                        localFunction),
            SwitchStatementSyntax @switch =>
                SwitchStatementVisitor
                    .Build(
                        @switch),
            TryStatementSyntax @try =>
                TryStatementVisitor
                    .Build(
                        @try),
            UsingStatementSyntax @using =>
                UsingStatementVisitor
                    .Build(
                        @using),
            _ when JumpStatementVisitor.IsJumpStatement(statement) =>
                JumpStatementVisitor
                    .Build(
                        statement),
            _ when LockFixedUnsafeStatementVisitor
                .IsLockFixedUnsafe(
                    statement) =>
                LockFixedUnsafeStatementVisitor
                    .Build(
                        statement),
            _ when LoopStatementVisitor.IsLoop(statement) =>
                LoopStatementVisitor
                    .Build(
                        statement),
            _ when UncommonStatementVisitor.IsUncommon(statement) =>
                UncommonStatementVisitor
                    .Build(
                        statement),
            _ =>
                throw new NotImplementedException(
                    $"statement kind {statement.GetType().Name} has no dispatch arm"),
        };

    /// <summary>
    /// Renders a block as just <c>"{\n…\n}"</c> with no leading newline — used when the
    /// caller has already emitted a line break before the open brace (e.g. a nested
    /// block statement, where <see cref="AppendStatementSeparator"/> places the line).
    /// </summary>
    private static DocConcat BuildBraced(
        BlockSyntax block)
    {
        if (block.Statements.Count == 0)
        {
            return BuildEmpty(
                block);
        }

        return BuildPopulated(
            block);
    }

    private static DocConcat BuildEmpty(
        BlockSyntax block)
    {
        // `{\n}` — Allman empty body. The leading newline is the caller's job.
        // When the close-brace's leading trivia carries comments authored inside
        // the empty braces (e.g. `{ // No rules }`), route them through
        // CommentVisitor at +1 indent so they survive round-trip, the `}` on the line
        // after the last one (the preceding shape: no blank line before the `}`).
        // A comment on the `{`'s line (`{ // note`) stays there; left out, the round-trip
        // check refused the file (found with audit L4, 2026-12-16).
        var openBraceComment
            = CommentVisitor
                .BuildTrailing(
                    block.OpenBraceToken);

        var doc
            = CommentVisitor
                .BuildLeadingAsPreceding(
                    block.CloseBraceToken);

        if (doc is DocEmpty)
        {
            return new DocConcat(
                [
                    new DocText(
                        "{"),
                    openBraceComment,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "}"),
                ]);
        }

        return new DocConcat(
            [
                new DocText(
                    "{"),
                openBraceComment,
                new DocIndent(
                    1,
                    doc),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);
    }

    private static DocConcat BuildPopulated(
        BlockSyntax block)
        // A comment on the `{`'s line (`{ // note`) stays there, ahead of the statements.
        => new DocConcat(
            [
                new DocText(
                    "{"),
                CommentVisitor
                    .BuildTrailing(
                        block.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildInnerBody(
                        block)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    // Statements followed by any comments stranded immediately before the close brace.
    // Without these comments the renderer drops trailing-of-method "// note" lines,
    // breaking round-trip on any body that ends with a comment instead of a statement.
    // The preceding shape leaves out the last comment's own line break: the `}` line's
    // break follows it, and both together printed a blank line before the `}`.
    private static DocConcat BuildInnerBody(
        BlockSyntax block)
    {
        var docConcat
            = BuildStatementList(
                block.Statements);

        var doc
            = CommentVisitor
                .BuildLeadingAsPreceding(
                    block.CloseBraceToken);

        if (doc is DocEmpty)
        {
            return docConcat;
        }

        return new DocConcat(
            [
                docConcat,
                doc,
            ]);
    }

    private static DocConcat BuildStatementList(
        SyntaxList<StatementSyntax> statements)
    {
        List<Doc> docList
            = new(
                statements.Count * 3);

        StatementSyntax? statementSyntax
            = null;

        foreach (var statement in statements)
        {
            AppendStatementSeparator(
                statement,
                docList,
                statementSyntax);

            docList
                .Add(
                    BuildStatement(
                        statement));

            statementSyntax
                = statement;
        }

        return new DocConcat(
            docList);
    }

    private static void AppendStatementSeparator(
        StatementSyntax current,
        List<Doc> docList,
        StatementSyntax? previous)
    {
        // Plan 4 Task 24i — "statements breathe": within a block body a blank line
        // separates EVERY pair of consecutive statements. The blank never precedes
        // the first statement (previous is null) nor follows the last (the close
        // brace is emitted directly, not through this boundary).
        if (previous is not null)
        {
            docList
                .Add(
                    LayoutConstants.BlankLine());
        }

        // Plan 4 Task 24e rule 6: a labeled statement's label de-indents one level
        // out from the surrounding statements, so the line break that places the
        // label is rendered at -1 indent. The labeled statement's own body emits a
        // further hard line back at the block indent before the inner statement.
        DocLine docLine
            = new(
                LineMode.Hard);

        docList
            .Add(
                current is LabeledStatementSyntax
                    ? new DocOutdent(
                        1,
                        docLine)
                    : docLine);
    }

    private static DocConcat BuildExpressionStatement(
        ExpressionStatementSyntax expressionStatement)
        // The expression visitor doesn't see (or render) the trailing
        // semicolon — that's part of the statement node, not the expression
        // — so we glue it on here. Plan 4 / Task 24c: an assignment statement
        // routes through AssignmentVisitor.BuildStatement so the `=` wraps onto
        // its own line when the right-hand side is multi-line.
        => new DocConcat(
            [
                BuildExpression(
                    expressionStatement.Expression),
                new DocText(
                    ";"),
            ]);

    private static Doc BuildExpression(
        ExpressionSyntax expression)
        => expression switch
        {
            AssignmentExpressionSyntax assignment =>
                AssignmentVisitor
                    .BuildStatement(
                        assignment),
            _ =>
                ExpressionVisitor
                    .Build(
                        expression),
        };
}
