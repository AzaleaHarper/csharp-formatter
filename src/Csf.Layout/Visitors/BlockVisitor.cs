using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a <see cref="BlockSyntax"/>: Allman braces (spec § 5) with one
/// blank line between consecutive statements and none after <c>{</c> or before <c>}</c>
/// (spec § 8). Dispatches every statement kind to its visitor.
/// </summary>
/// <remarks>
/// <see cref="Build"/> emits a leading hard line so a caller composes the block directly
/// after its header; <see cref="BuildBraced"/> is for a caller that has placed the line
/// itself.
/// </remarks>
internal static class BlockVisitor
{
    /// <summary>
    /// Renders a block with a leading hard line, shape <c>"\n{\n…\n}"</c>.
    /// </summary>
    public static Doc Build(
        BlockSyntax block)
        // A comment or directive between the header and its `{` (`#pragma warning restore`
        // above a method's brace) lives in the brace's leading trivia and keeps its place.
        => new DocConcat(
            [
                DocLine.Hard,
                CommentVisitor
                    .BuildLeading(
                        block
                            .OpenBraceToken),
                BuildBraced(
                    block)
            ]);

    /// <summary>
    /// Renders a statement list without braces, one level in, for a switch section that
    /// cannot be braced because a name it declares is shared across sections.
    /// </summary>
    public static Doc BuildBareStatementList(
        SyntaxList<StatementSyntax> statements)
        => new DocIndent(
            1,
            BuildStatementList(
                statements));

    /// <summary>
    /// Renders a bare control-flow body that
    /// <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> could not brace because
    /// it straddles a conditional directive.
    /// </summary>
    public static Doc BuildEmbedded(
        StatementSyntax statement)
        => BuildStatement(
            statement);

    /// <summary>
    /// Renders a function body: an empty one collapses to <c>" { }"</c> on the header's line
    /// (spec § 5) unless a comment inside needs its own line.
    /// </summary>
    public static Doc BuildFunctionBody(
        BlockSyntax block)
    {
        if (IsCollapsibleEmptyBody(
            block))
        {
            return new DocConcat(
                [
                    new DocText(
                        " {"),
                    CommentVisitor
                        .TrailingCommentsBeforeCloser(
                            block
                                .OpenBraceToken),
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
                    block
                        .CloseBraceToken)
            && !CommentVisitor
                .HasLeadingCommentOrDirective(
                    block
                        .OpenBraceToken)
            && !CommentVisitor
                .HasSameLineTrailingLineComment(
                    block
                        .OpenBraceToken)
            && !CommentVisitor
                .EndsWithLineComment(
                    block
                        .OpenBraceToken
                        .GetPreviousToken());

    /// <summary>
    /// Renders a top-level statement at the current indent, with no braces or surrounding
    /// lines.
    /// </summary>
    public static Doc BuildTopLevelStatement(
        StatementSyntax statement)
        => BuildStatement(
            statement);

    /// <summary>
    /// True when a blank line must separate a top-level statement from the one before it
    /// (spec § 8); <see cref="GlobalStatementVisitor"/> emits statements one per member
    /// rather than through the block's list.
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

        // Top-level statements take only the narrower rule: a blank around a block or jump
        // statement and after a multi-line declaration, never between two simple
        // statements (spec § 8).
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
            ExpressionStatementSyntax expressionStatement => BuildExpressionStatement(
                expressionStatement),
            IfStatementSyntax @if => IfStatementVisitor
                .Build(
                    @if),
            LocalDeclarationStatementSyntax local => LocalDeclarationVisitor
                .Build(
                    local),
            LocalFunctionStatementSyntax localFunction => LocalFunctionVisitor
                .Build(
                    localFunction),
            SwitchStatementSyntax @switch => SwitchStatementVisitor
                .Build(
                    @switch),
            TryStatementSyntax @try => TryStatementVisitor
                .Build(
                    @try),
            UsingStatementSyntax @using => UsingStatementVisitor
                .Build(
                    @using),
            _
                when JumpStatementVisitor
                    .IsJumpStatement(
                        statement)
                => JumpStatementVisitor
                    .Build(
                        statement),
            _
                when LockFixedUnsafeStatementVisitor
                    .IsLockFixedUnsafe(
                        statement)
                => LockFixedUnsafeStatementVisitor
                    .Build(
                        statement),
            _
                when LoopStatementVisitor
                    .IsLoop(
                        statement)
                => LoopStatementVisitor
                    .Build(
                        statement),
            _
                when UncommonStatementVisitor
                    .IsUncommon(
                        statement)
                => UncommonStatementVisitor
                    .Build(
                        statement),
            _ => throw new NotImplementedException(
                $"statement kind {statement.GetType().Name} has no dispatch arm"),
        };

    /// <summary>
    /// Renders <c>"{\n…\n}"</c> with no leading newline, for a caller that has already
    /// placed the line break.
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
        // Comments inside empty braces sit on the `{`'s line or in the `}`'s leading trivia;
        // the `}` follows the last one directly, with no blank line.
        var openBraceComment
            = CommentVisitor
                .BuildTrailing(
                    block
                        .OpenBraceToken);

        var doc
            = CommentVisitor
                .BuildLeadingAsPreceding(
                    block
                        .CloseBraceToken);

        if (doc is DocEmpty)
        {
            return new DocConcat(
                [
                    new DocText(
                        "{"),
                    openBraceComment,
                    DocLine.Hard,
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
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);
    }

    private static DocConcat BuildPopulated(
        BlockSyntax block)
        => new DocConcat(
            [
                new DocText(
                    "{"),
                CommentVisitor
                    .BuildTrailing(
                        block
                            .OpenBraceToken),
                new DocIndent(
                    1,
                    BuildInnerBody(
                        block)),
                DocLine.Hard,
                new DocText(
                    "}"),
            ]);

    // The comments before the `}` are built without their last line break: the `}` line
    // supplies it, and both together printed a blank line before the `}`.
    private static DocConcat BuildInnerBody(
        BlockSyntax block)
    {
        var docConcat
            = BuildStatementList(
                block
                    .Statements);

        var doc
            = CommentVisitor
                .BuildLeadingAsPreceding(
                    block
                        .CloseBraceToken);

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
        // One blank line between consecutive statements, none after `{` (spec § 8).
        if (previous is not null)
        {
            docList
                .Add(
                    LayoutConstants.BlankLine());
        }

        // A label sits one level out from the statements around it; the labeled statement
        // itself returns its body to the block indent.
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
        => new DocConcat(
            [
                BuildExpression(
                    expressionStatement
                        .Expression),
                new DocText(
                    ";"),
            ]);

    private static Doc BuildExpression(
        ExpressionSyntax expression)
        => expression switch
        {
            AssignmentExpressionSyntax assignment => AssignmentVisitor
                .BuildStatement(
                    assignment),
            _ => ExpressionVisitor
                .Build(
                    expression),
        };
}
