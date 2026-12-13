using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a <c>switch</c> <em>statement</em> into a <c>switch</c> <em>expression</em>
/// (spec § 4.12) when — and only when — every section has the convertible shape:
/// either every section body is a single <c>return &lt;expr&gt;;</c> (producing
/// <c>return governing switch { … };</c>) or every section body assigns the
/// <em>same</em> lvalue and then <c>break</c>s (producing
/// <c>lvalue = governing switch { … };</c>).
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARDS — a switch statement is converted only under all of:
/// </para>
/// <list type="bullet">
///   <item>Every section has exactly one <c>case</c>/<c>default</c> label. A section
///     with stacked labels (<c>case 1: case 2:</c>) is not a 1:1 arm and is skipped —
///     a conservative bar that avoids reasoning about <c>or</c>-pattern arms.</item>
///   <item>No section contains <c>goto case</c> / <c>goto default</c>: arm bodies
///     cannot jump between each other.</item>
///   <item>Every section body is the convertible shape — all <c>return</c>, or all
///     same-lvalue assign + <c>break</c>. Mixed shapes are skipped.</item>
///   <item>The switch is <em>exhaustive</em>: it has a <c>default</c> section, or its
///     governing expression is an <c>enum</c> whose every member is matched by a
///     constant pattern. A switch <em>expression</em> throws
///     <c>SwitchExpressionException</c> on no match, whereas a non-exhaustive switch
///     <em>statement</em> silently falls through — converting the latter would change
///     behaviour, so it is left alone.</item>
/// </list>
/// <para>
/// A constant <c>case</c> label becomes a constant-pattern arm; a pattern label
/// (with or without a <c>when</c> guard) carries its pattern and guard verbatim onto
/// the arm; <c>default:</c> becomes the discard arm <c>_</c>. Arm bodies reuse the
/// original expression nodes so their tokens keep parser-supplied trivia.
/// </para>
/// </remarks>
public sealed class SwitchToExpressionRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public SwitchToExpressionRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    /// <summary>
    /// An assignment section is <c>lvalue = expr; break;</c> — exactly a simple
    /// assignment statement followed by a bare <c>break</c>.
    /// </summary>
    private static AssignmentExpressionSyntax? AssignedValue(
        SwitchSectionSyntax section)
    {
        // A C# 15 `break label;` may leave an enclosing loop, and no arm can carry the label.
        if (section
                .Statements is not [
                ExpressionStatementSyntax expressionStatement,
                BreakStatementSyntax
                {
                    Name: null
                }
            ])
        {
            return null;
        }

        if (expressionStatement
                .Expression is not AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
            } assignment)
        {
            return null;
        }

        return assignment;
    }

    private static SwitchExpressionArmSyntax BuildArm(
        SwitchSectionSyntax section,
        ExpressionSyntax value)
    {
        var switchLabelSyntax
            = section
                .Labels[0];

        return SwitchExpressionArm(
            PatternFor(
                switchLabelSyntax)
                .WithLeadingTrivia(
                    switchLabelSyntax.GetLeadingTrivia()),
            WhenClauseFor(
                switchLabelSyntax),
            value.WithoutTrivia());
    }

    private static PatternSyntax PatternFor(
        SwitchLabelSyntax label)
        => label switch
        {
            CasePatternSwitchLabelSyntax patternLabel =>
                patternLabel
                    .Pattern,
            CaseSwitchLabelSyntax constantLabel => ConstantPattern(
                constantLabel
                    .Value
                    .WithoutTrivia()),
            _ => DiscardPattern(),
        };

    private static WhenClauseSyntax? WhenClauseFor(
        SwitchLabelSyntax label)
        => label is CasePatternSwitchLabelSyntax
        {
            WhenClause: { } whenClause
        }
            ? whenClause
                .WithoutTrivia()
            : null;

    // --- switch-expression construction -----------------------------------
    private static SwitchExpressionSyntax BuildSwitchExpression(
        IReadOnlyList<(SwitchSectionSyntax Section, ExpressionSyntax Value)>
            arms,
        SwitchStatementSyntax switchStatement)
    {
        var expressionArms
            = arms
                .Select(arm => BuildArm(arm.Section, arm.Value));

        return SwitchExpression(
            switchStatement
                .Expression
                .WithoutTrivia(),
            SeparatedList(
                expressionArms));
    }

    private static bool ContainsGotoCase(
        SwitchStatementSyntax switchStatement)
        => switchStatement
            .Sections
            .SelectMany(section => section.Statements)
            .SelectMany(statement => statement.DescendantNodesAndSelf())
            .Any(
                IsGotoCaseOrDefault);

    // --- assignment form ---------------------------------------------------
    private ExpressionStatementSyntax? ConvertToAssignment(
        SwitchStatementSyntax switchStatement)
    {
        if (!IsConvertibleShell(
            switchStatement))
        {
            return null;
        }

        List<(SwitchSectionSyntax Section, ExpressionSyntax Value)> arms
            = [];

        ExpressionSyntax? expressionSyntax
            = null;

        foreach (SwitchSectionSyntax section in switchStatement
                .Sections)
        {
            if (AssignedValue(
                    section) is not AssignmentExpressionSyntax assignment)
            {
                return null;
            }

            if (expressionSyntax is null)
            {
                expressionSyntax
                    = assignment
                        .Left;
            }
            else if (!SameLvalue(
                expressionSyntax,
                assignment.Left))
            {
                return null;
            }

            arms
                .Add(
                    (
                        section,
                        assignment
                            .Right));
        }

        if (expressionSyntax is null)
        {
            return null;
        }

        var switchExpressionSyntax
            = BuildSwitchExpression(
                arms,
                switchStatement);

        var assignmentExpressionSyntax
            = AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                expressionSyntax.WithoutTrivia(),
                switchExpressionSyntax);

        return ExpressionStatement(
            assignmentExpressionSyntax)
            .WithLeadingTrivia(
                switchStatement.GetLeadingTrivia())
            .WithTrailingTrivia(
                switchStatement.GetTrailingTrivia());
    }

    // --- shared shape checks ----------------------------------------------
    /// <summary>
    /// The structural prerequisites independent of the section-body shape: at least
    /// one section, every section single-labelled, no jump between sections, and the
    /// switch exhaustive.
    /// </summary>
    private bool IsConvertibleShell(
        SwitchStatementSyntax switchStatement)
        => switchStatement.Sections.Count > 0
            && switchStatement
                .Sections
                .All(
                    IsSingleLabelSection)
            && !ContainsGotoCase(
                switchStatement)
            && IsExhaustive(
                switchStatement);

    private bool IsExhaustive(
        SwitchStatementSyntax switchStatement)
    {
        if (HasDefaultLabel(switchStatement))
        {
            return true;
        }

        return CoversEveryEnumMember(
            switchStatement);
    }

    private static bool HasDefaultLabel(
        SwitchStatementSyntax switchStatement)
        => switchStatement
            .Sections
            .SelectMany(section => section.Labels)
            .Any(label => label is DefaultSwitchLabelSyntax);

    /// <summary>
    /// A <c>default</c>-less switch is still exhaustive when the governing expression
    /// is a non-nullable <c>enum</c> and every declared enum member appears as a
    /// constant <c>case</c> label (no <c>when</c> guard — a guarded label does not
    /// unconditionally cover its value).
    /// </summary>
    private bool CoversEveryEnumMember(
        SwitchStatementSyntax switchStatement)
    {
        if (_model
                .GetTypeInfo(
                    switchStatement.Expression)
                .Type is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Enum
            } enumType)
        {
            return false;
        }

        HashSet<ISymbol> declaredMembers
            = new(
                enumType
                    .GetMembers()
                    .OfType<IFieldSymbol>(),
                SymbolEqualityComparer.Default);

        HashSet<ISymbol> coveredMembers
            = new(
                SymbolEqualityComparer.Default);

        foreach (CaseSwitchLabelSyntax label in UnguardedConstantLabels(
                switchStatement))
        {
            if (_model
                    .GetSymbolInfo(
                        label.Value)
                    .Symbol is IFieldSymbol field)
            {
                coveredMembers
                    .Add(
                        field);
            }
        }

        return coveredMembers
            .IsSupersetOf(
                declaredMembers);
    }

    private static IEnumerable<CaseSwitchLabelSyntax> UnguardedConstantLabels(
        SwitchStatementSyntax switchStatement)
        => switchStatement
            .Sections
            .SelectMany(section => section.Labels)
            .OfType<CaseSwitchLabelSyntax>();

    private static bool SameLvalue(
        ExpressionSyntax first,
        ExpressionSyntax second)
        => SyntaxFactory
            .AreEquivalent(
                first.WithoutTrivia(),
                second.WithoutTrivia());

    // --- return form -------------------------------------------------------
    private ReturnStatementSyntax? ConvertToReturn(
        SwitchStatementSyntax switchStatement)
    {
        if (!IsConvertibleShell(
            switchStatement))
        {
            return null;
        }

        List<(SwitchSectionSyntax Section, ExpressionSyntax Value)> arms
            = [];

        foreach (SwitchSectionSyntax section in switchStatement
                .Sections)
        {
            if (ReturnedExpression(
                    section) is not ExpressionSyntax expression)
            {
                return null;
            }

            arms
                .Add(
                    (
                        section,
                        expression));
        }

        var switchExpressionSyntax
            = BuildSwitchExpression(
                arms,
                switchStatement);

        return ReturnStatement(
            switchExpressionSyntax)
            .WithLeadingTrivia(
                switchStatement.GetLeadingTrivia())
            .WithTrailingTrivia(
                switchStatement.GetTrailingTrivia());
    }

    private static ExpressionSyntax? ReturnedExpression(
        SwitchSectionSyntax section)
    {
        if (SoleStatement(
                section) is not ReturnStatementSyntax
            {
                Expression: { } expression
            })
        {
            return null;
        }

        return expression;
    }

    /// <summary>
    /// The lone statement of a section, ignoring a trailing <c>break</c> — a
    /// <c>return</c> section is <c>{ return expr; }</c>; the <c>return</c> ends control
    /// flow so a following <c>break</c> would be unreachable and is not expected.
    /// </summary>
    private static StatementSyntax? SoleStatement(
        SwitchSectionSyntax section)
        => section
            .Statements is [
            StatementSyntax statement
        ]
            ? statement
            : null;

    private static bool IsGotoCaseOrDefault(
        SyntaxNode node)
        => node is GotoStatementSyntax
            && (node
                .IsKind(
                    SyntaxKind.GotoCaseStatement)
                || node
                    .IsKind(
                        SyntaxKind.GotoDefaultStatement));

    public override SyntaxNode? VisitSwitchStatement(
        SwitchStatementSyntax node)
    {
        var switchStatementSyntax
            = (SwitchStatementSyntax)base
                .VisitSwitchStatement(
                    node)!;

        if (ConvertToReturn(
                switchStatementSyntax) is ReturnStatementSyntax returnStatement)
        {
            return returnStatement;
        }

        if (ConvertToAssignment(
                switchStatementSyntax) is ExpressionStatementSyntax assignmentStatement)
        {
            return assignmentStatement;
        }

        return switchStatementSyntax;
    }

    private static bool IsSingleLabelSection(
        SwitchSectionSyntax section)
        => section.Labels.Count == 1;
}
