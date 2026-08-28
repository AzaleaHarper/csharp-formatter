using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a redundant <c>else</c> (spec § 4.12, house rule 5): when an <c>if</c>'s
/// then-branch <em>always</em> exits the current control flow — every path through it
/// ends in <c>return</c> / <c>throw</c> / <c>break</c> / <c>continue</c> — the <c>else</c>
/// can never be reached "around" the <c>if</c>, so its body is dedented to follow the
/// <c>if</c> and the <c>else</c> keyword is dropped:
/// <code>
/// if (c) return x; else return y;        →  if (c) return x; return y;
/// if (c) { Log(); return; } else { P(); } →  if (c) { Log(); return; } P();
/// if (!ok) throw new E(); else DoWork();  →  if (!ok) throw new E(); DoWork();
/// </code>
/// The happy path then sits at minimal indentation instead of inside an <c>else</c>.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD 1 — the then-branch must always exit. The rewrite is sound only when
/// control can <em>never</em> fall off the end of the then-branch: otherwise, dropping the
/// <c>else</c> would let the (formerly mutually-exclusive) else-body run after the
/// then-body for a truthy condition. This is decided by Roslyn's
/// <see cref="ControlFlowAnalysis"/>: the then-branch qualifies only when
/// <see cref="ControlFlowAnalysis.Succeeded"/> is <c>true</c> and
/// <see cref="ControlFlowAnalysis.EndPointIsReachable"/> is <c>false</c> — covering a bare
/// <c>return</c>/<c>throw</c>/<c>break</c>/<c>continue</c>, a nested all-paths-exit
/// (<c>if/else</c> where both arms exit), and so on. A then-branch that can fall through
/// has a reachable end point and is KEPT; if the analysis does not succeed, the
/// <c>if</c>/<c>else</c> is KEPT.
/// </para>
/// <para>
/// CORRECTNESS GUARD 2 — lifting the else-body must not collide with the enclosing block's
/// locals. The else-body's statements move into the block that contains the <c>if</c>, so
/// any local they declare enters that block's scope; if such a name is already declared by
/// another statement of the block, the lift is illegal (CS0128 / CS0136). This is checked
/// precisely via <see cref="LiftedLocalScope.LiftingCollides"/> — the same shared helper
/// <see cref="InvertIfRewriter"/> uses — so an else-body declaring a local whose name
/// does <em>not</em> clash with any sibling still folds.
/// </para>
/// <para>
/// V1 SCOPE.
/// </para>
/// <list type="bullet">
///   <item><b>No <c>else if</c> chains.</b> When <c>else</c>'s statement is itself an
///     <see cref="IfStatementSyntax"/> the clause is an <c>else if</c>; folding it would
///     dedent the chain's trailing arm and is out of v1 scope, so it is KEPT.</item>
///   <item><b>Direct block children only.</b> Only an <c>if</c> that is a direct statement
///     of the visited <see cref="BlockSyntax"/> is folded. An <c>if</c>/<c>else</c> that is
///     the unbraced body of another statement (<c>if (outer) if (c) return; else X();</c>)
///     is not a block child, so it is naturally left alone — the lifted else-body has no
///     statement list to be lifted into.</item>
///   <item><b>No preprocessor directives.</b> An <c>if</c> whose span contains any
///     <c>#if</c>/<c>#endif</c>/<c>#region</c> directive trivia is KEPT — moving statements
///     across a directive boundary could unbalance the directives.</item>
///   <item><b>No comment loss.</b> A comment on the <c>else</c> keyword's own line
///     (<c>}</c><c>// before else</c><c>else</c>) is relocated to lead the first lifted
///     statement so it survives. Any other comment attached to the dropped scaffolding
///     (the <c>else</c> keyword's trailing trivia, or — for a block body — its braces)
///     cannot be cleanly relocated, so such an <c>if</c>/<c>else</c> is KEPT.</item>
/// </list>
/// <para>
/// As with the sibling semantic rewriters, every guard queries the
/// <see cref="SemanticModel"/> and inspects shape on the ORIGINAL block's subtrees — the
/// model is bound to the pre-pass tree and the visited copies are detached — while the
/// emitted statements are taken from the VISITED copies so inner rewrites are preserved.
/// The Doc renderer re-derives all indentation, so the lifted statements need no
/// reindentation; the round-trip check guards token-stream fidelity.
/// </para>
/// </remarks>
public sealed class RedundantElseRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public RedundantElseRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    private static bool BraceHasComment(
        SyntaxToken brace)
        => HasComment(
            brace
                .LeadingTrivia)
            || HasComment(
                brace
                    .TrailingTrivia);

    private static bool HasComment(
        SyntaxTriviaList triviaList)
        => triviaList
            .Any(
                IsComment);

    // An `else { }` whose body is an empty block has nothing to lift — folding it would
    // only delete the empty else and leave the if as the block's trailing statement.
    // Beyond being pointless churn, that hands InvertIfRewriter (which runs EARLIER in the
    // same pipeline, so it consumes the shape only on the NEXT format pass) a trailing
    // return-guard if to invert — breaking format(format(x)) == format(x). Keeping an empty
    // else closes that idempotency trap.
    private static bool ElseBodyIsEmpty(
        ElseClauseSyntax elseClause)
        => elseClause.Statement is BlockSyntax { Statements.Count: 0 };

    // True only for the local-collision case (guard 2). The control-flow exit guard and
    // the syntactic v1-scope guards are checked separately in IsFoldable.
    //
    // The lifted else-body joins the enclosing block's scope alongside TWO sets of locals:
    // the block's OTHER statements (a name clash there is CS0128), AND the surviving
    // then-branch, which stays nested inside the now-else-less `if` so a lifted else-local
    // would enclose — and thus illegally shadow (CS0136) — a then-local of the same name.
    // Both must be in the destination set: a mutually-exclusive
    // `if (c) { int x; … } else { int x; … }` is legal today but would fold to an
    // uncompilable shadow if the then-branch were not considered.
    private static bool ElseBodyLiftCollides(
        BlockSyntax enclosingBlock,
        IfStatementSyntax originalIf)
        => LiftedLocalScope.CollidesWith(
            LiftDestinations(
                enclosingBlock,
                originalIf),
            originalIf
                .Else!
                .Statement);

    // The subtrees the lifted else-body comes to share scope with: every statement of the
    // enclosing block other than the `if` itself, plus the surviving then-branch (which the
    // lift now encloses).
    private static IEnumerable<SyntaxNode> LiftDestinations(
        BlockSyntax enclosingBlock,
        IfStatementSyntax originalIf)
        => enclosingBlock
            .Statements
            .Where(statement => statement != originalIf)
            .Append(
                originalIf
                    .Statement);

    // The else-body statements that move out to follow the if: a block else contributes
    // its `.Statements`; an unbraced else contributes its single statement. The first of
    // them inherits the else keyword's own-line comment so no comment is lost.
    private static SyntaxList<StatementSyntax> ElseBodyToLift(
        IfStatementSyntax visitedIf)
    {
        var elseClauseSyntax
            = visitedIf
                .Else!;

        var statements
            = elseClauseSyntax
                .Statement is BlockSyntax block
                ? block
                    .Statements
                : [
                    elseClauseSyntax
                        .Statement
                ];

        return RelocateElseKeywordComment(
            elseClauseSyntax,
            statements);
    }

    // Prepends the else keyword's leading trivia (which carries any own-line comment such
    // as `// before else`) to the first lifted statement's leading trivia. The renderer
    // ignores the whitespace and re-emits only the comment, above the statement. With no
    // statements to lift (an empty block else) there is nothing to carry it onto — but such
    // a fold drops only an empty block, and IsFoldableShape already vetoes a brace comment,
    // so no comment is lost.
    private static SyntaxList<StatementSyntax> RelocateElseKeywordComment(
        ElseClauseSyntax elseClause,
        SyntaxList<StatementSyntax> statements)
    {
        if (statements.Count == 0)
        {
            return statements;
        }

        var first
            = statements[0];

        var withComment
            = first
                .WithLeadingTrivia(
                    elseClause
                        .ElseKeyword
                        .LeadingTrivia
                        .AddRange(
                            first
                                .GetLeadingTrivia()));

        return statements
            .Replace(
                first,
                withComment);
    }

    // A comment on the else keyword's own line is relocatable (moved onto the first lifted
    // statement). Any OTHER comment on the dropped scaffolding — the else keyword's
    // trailing trivia, or, when the body is a block, either brace — would be lost by the
    // fold, so its presence vetoes the rewrite.
    private static bool ElseScaffoldingHasUnrelocatableComment(
        ElseClauseSyntax elseClause)
    {
        if (HasComment(elseClause.ElseKeyword.TrailingTrivia))
        {
            return true;
        }

        if (elseClause
                .Statement is not BlockSyntax block)
        {
            return false;
        }

        return BraceHasComment(
            block
                .OpenBraceToken)
            || BraceHasComment(
                block
                    .CloseBraceToken);
    }

    // Emits the rewritten form of one statement: when the original is a foldable
    // if/else, the visited if with its else stripped followed by the lifted (visited)
    // else-body; otherwise the visited statement unchanged.
    private IEnumerable<StatementSyntax> FoldAt(
        int index,
        BlockSyntax originalBlock,
        StatementSyntax originalStatement,
        BlockSyntax visitedBlock)
    {
        var statementSyntax
            = visitedBlock
                .Statements[index];

        if (originalStatement is not IfStatementSyntax originalIf
            || !IsFoldable(originalBlock, originalIf))
        {
            return [
                statementSyntax
            ];
        }

        var ifStatementSyntax
            = (IfStatementSyntax)statementSyntax;

        return [
            ifStatementSyntax
                .WithElse(
                    null),
            ..ElseBodyToLift(
                ifStatementSyntax),
        ];
    }

    private bool IsFoldable(
        BlockSyntax originalBlock,
        IfStatementSyntax originalIf)
    {
        if (!IsFoldableShape(
            originalIf))
        {
            return false;
        }

        if (!ThenAlwaysExits(
            originalIf))
        {
            return false;
        }

        return !ElseBodyLiftCollides(
            originalBlock,
            originalIf);
    }

    // The purely syntactic v1-scope gates: a non-null else that is not an `else if`, has a
    // non-empty body, no preprocessor directives anywhere in the if, and no comment on the
    // dropped scaffolding that cannot be relocated.
    private static bool IsFoldableShape(
        IfStatementSyntax ifStatement)
    {
        if (ifStatement
                .Else is not ElseClauseSyntax elseClause)
        {
            return false;
        }

        if (elseClause.Statement is IfStatementSyntax)
        {
            return false;
        }

        if (ElseBodyIsEmpty(elseClause))
        {
            return false;
        }

        if (ifStatement.ContainsDirectives)
        {
            return false;
        }

        return !ElseScaffoldingHasUnrelocatableComment(
            elseClause);
    }

    private bool ThenAlwaysExits(
        IfStatementSyntax originalIf)
    {
        var controlFlowAnalysis
            = _model
                .AnalyzeControlFlow(
                    originalIf
                        .Statement);

        return controlFlowAnalysis is
        {
            EndPointIsReachable: false,
            Succeeded: true,
        };
    }

    private static bool IsComment(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineDocumentationCommentTrivia);

    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        var blockSyntax
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        // base.VisitBlock rewrites each statement 1:1, so the visited block has the same
        // statement count as the original — index i pairs the visited statement with the
        // ORIGINAL node.Statements[i] that the SemanticModel-bound guards must inspect.
        var rewrittenStatements
            = node
                .Statements
                .SelectMany(
                    (originalStatement, index) =>
                        FoldAt(
                            index,
                            node,
                            originalStatement,
                            blockSyntax));

        return blockSyntax
            .WithStatements(
                List(
                    rewrittenStatements));
    }
}
