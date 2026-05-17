using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="BlockSyntax"/> (a brace-delimited list of statements).
/// Spec § 4.5 (Allman: <c>{</c> and <c>}</c> on their own lines), § 4.8 (one blank line
/// AROUND control-transfer statements — return, break, continue, throw, yield, AND a
/// blank line BEFORE block statements — if/while/for/foreach/do/switch/try/using/
/// lock/fixed/unsafe), § 4.9 (canonical spacing inside individual statements via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>).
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
    public static Doc Build(BlockSyntax block)
        => new DocConcat([new DocLine(LineMode.Hard), BuildBraced(block)]);

    /// <summary>
    /// Renders a function body block (method / constructor / destructor / operator /
    /// local function). An EMPTY body collapses to <c>" { }"</c> on the same line as
    /// the header — spec § 4.5 / Plan 4 Task 24e rule 1; a populated body keeps the
    /// Allman <c>"\n{\n…\n}"</c> shape. An empty body that carries interior comments
    /// stays Allman so the comments survive on their own line.
    /// </summary>
    public static Doc BuildFunctionBody(BlockSyntax block)
    {
        if (IsCollapsibleEmptyBody(block))
        {
            return new DocText(" { }");
        }
        return Build(block);
    }

    private static bool IsCollapsibleEmptyBody(BlockSyntax block)
        => block.Statements.Count == 0
            && CommentVisitor.BuildLeading(block.CloseBraceToken) is DocEmpty;

    /// <summary>
    /// Renders a bare statement list — no surrounding braces — at +1 indent, each
    /// statement on its own line. Used by <see cref="SwitchStatementVisitor"/> for
    /// the rare un-braceable case body (cross-section-scope switch); the caller
    /// emits the <c>case X:</c> label, this lays the statements one level beneath.
    /// </summary>
    public static Doc BuildBareStatementList(SyntaxList<StatementSyntax> statements)
        => new DocIndent(1, BuildStatementList(statements));

    /// <summary>
    /// Renders a single statement (with its own leading/trailing comments) at the
    /// caller's current indent — no braces, no surrounding lines. Used by
    /// <see cref="GlobalStatementVisitor"/> for top-level statements, which sit at
    /// column 0 of the compilation unit; every statement kind is already supported
    /// by the shared dispatch.
    /// </summary>
    public static Doc BuildTopLevelStatement(StatementSyntax statement)
        => BuildStatement(statement);

    /// <summary>
    /// True when a blank line must separate a top-level statement from the one before
    /// it — the same spec § 4.8 rule a block uses, exposed for the compilation-unit
    /// level where <see cref="GlobalStatementVisitor"/> emits statements one per
    /// member rather than through <see cref="BuildStatementList"/>.
    /// </summary>
    public static bool TopLevelBoundaryRequiresBlankLine(
        StatementSyntax? previous,
        StatementSyntax current)
        => BoundaryRequiresBlankLine(
            previous,
            previous is null ? null : BuildStatement(previous),
            current,
            BuildStatement(current));

    private static void AppendStatementSeparator(
        List<Doc> docList,
        StatementSyntax? previous,
        Doc? previousDoc,
        StatementSyntax current,
        Doc currentDoc)
    {
        // Hard line BEFORE each statement places it on its own line at the +1 indent
        // set by BuildPopulated's DocIndent. Per spec § 4.8, insert an extra blank line
        // when EITHER the previous OR the current statement is "block-like" — same
        // shape as TypeVisitor's inter-member blank rule.
        if (BoundaryRequiresBlankLine(previous, previousDoc, current, currentDoc))
        {
            docList.Add(LayoutConstants.BlankLine());
        }
        // Plan 4 Task 24e rule 6: a labeled statement's label de-indents one level
        // out from the surrounding statements, so the line break that places the
        // label is rendered at -1 indent. The labeled statement's own body emits a
        // further hard line back at the block indent before the inner statement.
        var separatorLine = new DocLine(LineMode.Hard);
        docList.Add(current is LabeledStatementSyntax
            ? new DocOutdent(1, separatorLine)
            : separatorLine);
    }

    private static bool BoundaryRequiresBlankLine(
        StatementSyntax? previous,
        Doc? previousDoc,
        StatementSyntax current,
        Doc currentDoc)
    {
        if (previous is null)
        {
            return false;
        }
        _ = currentDoc;
        // A blank line falls before / after any block or jump statement (spec § 4.8),
        // and after a multi-line local declaration or local function (Plan 4 Task 24f
        // gap 2). A simple expression statement or a single-line declaration never
        // triggers a blank.
        return IsBlockOrJump(previous)
            || IsBlockOrJump(current)
            || IsMultiLineLocalDeclaration(previous, previousDoc!);
    }

    private static bool IsBlockOrJump(StatementSyntax statement)
        => IsBlockStatement(statement) || JumpStatementVisitor.IsJumpStatement(statement);

    private static bool IsMultiLineLocalDeclaration(StatementSyntax statement, Doc statementDoc)
        => statement is LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax
            && DocShape.IsMultiLine(statementDoc);

    /// <summary>
    /// True for "block statements" — control-flow statements that introduce their own
    /// braced body. Per spec § 4.8, a blank line precedes any block statement that
    /// follows another statement. Task 12 covers <see cref="IfStatementSyntax"/>; Task
    /// 13 extends to <c>for</c>/<c>foreach</c>/<c>while</c>/<c>do</c>/<c>switch</c>;
    /// Task 14 adds <c>try</c>/<c>using</c>/<c>fixed</c>/<c>lock</c>/<c>unsafe</c>.
    /// </summary>
    private static bool IsBlockStatement(StatementSyntax statement)
        => statement is IfStatementSyntax or SwitchStatementSyntax or TryStatementSyntax
            or UsingStatementSyntax or CheckedStatementSyntax
            || LockFixedUnsafeStatementVisitor.IsLockFixedUnsafe(statement)
            || LoopStatementVisitor.IsLoop(statement);

    /// <summary>
    /// Renders a block as just <c>"{\n…\n}"</c> with no leading newline — used when the
    /// caller has already emitted a line break before the open brace (e.g. a nested
    /// block statement, where <see cref="AppendStatementSeparator"/> places the line).
    /// </summary>
    private static DocConcat BuildBraced(BlockSyntax block)
    {
        if (block.Statements.Count == 0)
        {
            return BuildEmpty(block);
        }
        return BuildPopulated(block);
    }

    private static DocConcat BuildEmpty(BlockSyntax block)
    {
        // `{\n}` — Allman empty body. The leading newline is the caller's job.
        // When the close-brace's leading trivia carries comments authored inside
        // the empty braces (e.g. `{ // No rules }`), route them through
        // CommentVisitor at +1 indent so they survive round-trip.
        var closeBraceComments = CommentVisitor.BuildLeading(block.CloseBraceToken);
        if (closeBraceComments is DocEmpty)
        {
            return new DocConcat(
                [
                    new DocText("{"),
                    new DocLine(LineMode.Hard),
                    new DocText("}"),
                ]);
        }

        return new DocConcat(
            [
                new DocText("{"),
                new DocIndent(1, new DocConcat(
                    [
                        new DocLine(LineMode.Hard),
                        closeBraceComments,
                    ])),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);
    }

    private static DocConcat BuildExpressionStatement(ExpressionStatementSyntax expressionStatement)
        // The expression visitor doesn't see (or render) the trailing
        // semicolon — that's part of the statement node, not the expression
        // — so we glue it on here. Plan 4 / Task 24c: an assignment statement
        // routes through AssignmentVisitor.BuildStatement so the `=` wraps onto
        // its own line when the right-hand side is multi-line.
        => new DocConcat(
            [
                BuildExpression(expressionStatement.Expression),
                new DocText(";"),
            ]);

    private static Doc BuildExpression(ExpressionSyntax expression) => expression switch
    {
        AssignmentExpressionSyntax assignment => AssignmentVisitor.BuildStatement(assignment),
        _ => ExpressionVisitor.Build(expression),
    };

    private static DocConcat BuildPopulated(BlockSyntax block)
        => new DocConcat(
            [
                new DocText("{"),
                new DocIndent(1, BuildStatementList(block.Statements)),
                new DocLine(LineMode.Hard),
                new DocText("}"),
            ]);

    private static DocConcat BuildStatement(StatementSyntax statement)
        => new(
            [
                CommentVisitor.BuildLeading(statement),
                BuildStatementBody(statement),
                CommentVisitor.BuildTrailing(statement),
            ]);

    private static Doc BuildStatementBody(StatementSyntax statement) => statement switch
    {
        BlockSyntax block => BuildBraced(block),
        ExpressionStatementSyntax expressionStatement => BuildExpressionStatement(expressionStatement),
        IfStatementSyntax @if => IfStatementVisitor.Build(@if),
        LocalDeclarationStatementSyntax local => LocalDeclarationVisitor.Build(local),
        LocalFunctionStatementSyntax localFunction => LocalFunctionVisitor.Build(localFunction),
        SwitchStatementSyntax @switch => SwitchStatementVisitor.Build(@switch),
        TryStatementSyntax @try => TryStatementVisitor.Build(@try),
        UsingStatementSyntax @using => UsingStatementVisitor.Build(@using),
        _ when JumpStatementVisitor.IsJumpStatement(statement) => JumpStatementVisitor.Build(statement),
        _ when LockFixedUnsafeStatementVisitor.IsLockFixedUnsafe(statement) => LockFixedUnsafeStatementVisitor.Build(statement),
        _ when LoopStatementVisitor.IsLoop(statement) => LoopStatementVisitor.Build(statement),
        _ when UncommonStatementVisitor.IsUncommon(statement) => UncommonStatementVisitor.Build(statement),
        _ => throw new NotImplementedException(
            $"statement kind {statement.GetType().Name} has no dispatch arm"),
    };

    private static DocConcat BuildStatementList(SyntaxList<StatementSyntax> statements)
    {
        var docList = new List<Doc>(statements.Count * 3);
        StatementSyntax? previous = null;
        Doc? previousDoc = null;
        foreach (var statement in statements)
        {
            var statementDoc = BuildStatement(statement);
            AppendStatementSeparator(docList, previous, previousDoc, statement, statementDoc);
            docList.Add(statementDoc);
            previous = statement;
            previousDoc = statementDoc;
        }
        return new DocConcat(docList);
    }
}
