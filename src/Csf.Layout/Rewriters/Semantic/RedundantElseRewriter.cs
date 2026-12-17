using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Drops an <c>else</c> whose <c>if</c> branch always exits (every path ends in
/// <c>return</c>, <c>throw</c>, <c>break</c> or <c>continue</c>) and dedents its body to follow
/// the <c>if</c> (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// The fold is sound only when control can never fall off the end of the then-branch, else the
/// formerly exclusive else-body would run after it; Roslyn's <see cref="ControlFlowAnalysis"/>
/// decides, and an analysis that does not succeed keeps the <c>else</c>. The lifted statements
/// also enter the enclosing block's scope, so a local they declare must not clash with the
/// block's other statements or with the surviving then-branch
/// (<see cref="LiftedLocalScope"/>).
/// </para>
/// <para>
/// An <c>else if</c> chain is left alone (folding would dedent only its trailing arm), as is an
/// <c>if</c> containing a preprocessor directive (moving statements across it could unbalance
/// the directives) and one with a comment on scaffolding the fold drops that cannot be
/// relocated. Guards inspect the original subtrees, which the model is bound to; emitted
/// statements come from the visited copies so inner rewrites survive.
/// </para>
/// </remarks>
public sealed class RedundantElseRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public RedundantElseRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        var blockSyntax
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        // base.VisitBlock rewrites statements 1:1, so index i pairs the visited statement with
        // the original the model-bound guards must inspect.
        var rewrittenStatements
            = node
                .Statements
                .SelectMany(
                    (originalStatement, index) => FoldAt(
                        index,
                        node,
                        originalStatement,
                        blockSyntax));

        return blockSyntax
            .WithStatements(
                List(
                    rewrittenStatements));
    }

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
            || !IsFoldable(
                originalBlock,
                originalIf))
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

        if (ElseBodyIsEmpty(
            elseClause))
        {
            return false;
        }

        if (ifStatement
            .ContainsDirectives)
        {
            return false;
        }

        return !ElseScaffoldingHasUnrelocatableComment(
            elseClause);
    }

    // Dropping an empty `else { }` would leave a trailing guard `if` for InvertIfRewriter, which
    // runs earlier in the pipeline and so would only see it on the next format: the output would
    // change between runs. Keeping the empty else closes that idempotency trap.
    private static bool ElseBodyIsEmpty(
        ElseClauseSyntax elseClause)
        => elseClause
            .Statement is BlockSyntax
        {
            Statements.Count: 0
        };

    // A comment on the else keyword's own line moves onto the first lifted statement; one in the
    // keyword's trailing trivia or on either brace has nowhere to go and would be lost.
    private static bool ElseScaffoldingHasUnrelocatableComment(
        ElseClauseSyntax elseClause)
    {
        if (HasComment(
            elseClause
                .ElseKeyword
                .TrailingTrivia))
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
                CommentTrivia.IsAny);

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

    private static bool ElseBodyLiftCollides(
        BlockSyntax enclosingBlock,
        IfStatementSyntax originalIf)
        => LiftedLocalScope
            .CollidesWith(
                LiftDestinations(
                    enclosingBlock,
                    originalIf),
                originalIf
                    .Else!
                    .Statement);

    // The surviving then-branch counts too: `if (c) { int x; } else { int x; }` is legal, but a
    // lifted else-local would enclose and illegally shadow the then-local (CS0136).
    private static IEnumerable<SyntaxNode> LiftDestinations(
        BlockSyntax enclosingBlock,
        IfStatementSyntax originalIf)
        => enclosingBlock
            .Statements
            .Where(
                statement => statement != originalIf)
            .Append(
                originalIf
                    .Statement);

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

    // The renderer ignores the carried whitespace and re-emits only the comment above the
    // statement.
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
}
