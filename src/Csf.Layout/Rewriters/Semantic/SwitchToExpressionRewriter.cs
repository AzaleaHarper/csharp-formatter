using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a <c>switch</c> statement into a <c>switch</c> expression (spec § 12) when every
/// section is a single <c>return expr;</c>, or every section assigns the same lvalue and
/// <c>break</c>s.
/// </summary>
/// <remarks>
/// A switch expression throws <c>SwitchExpressionException</c> on no match where a
/// non-exhaustive switch statement falls through, so only an exhaustive statement (a
/// <c>default</c> section, or an enum whose every member is matched) is converted. A section
/// with stacked labels is skipped rather than reasoned about as an <c>or</c> pattern, and a
/// <c>goto case</c> anywhere rules the switch out since arms cannot jump to each other. Arm
/// bodies reuse the original expression nodes so their tokens keep parser-supplied trivia.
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
                switchStatement
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                switchStatement
                    .GetTrailingTrivia());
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

    private static StatementSyntax? SoleStatement(
        SwitchSectionSyntax section)
        => section
            .Statements is [
            StatementSyntax statement
        ]
            ? statement
            : null;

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
                assignment
                    .Left))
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
                expressionSyntax
                    .WithoutTrivia(),
                switchExpressionSyntax);

        return ExpressionStatement(
            assignmentExpressionSyntax)
            .WithLeadingTrivia(
                switchStatement
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                switchStatement
                    .GetTrailingTrivia());
    }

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

    private static bool IsSingleLabelSection(
        SwitchSectionSyntax section)
        => section.Labels.Count == 1;

    private static bool ContainsGotoCase(
        SwitchStatementSyntax switchStatement)
        => switchStatement
            .Sections
            .SelectMany(
                section => section
                    .Statements)
            .SelectMany(
                statement => statement
                    .DescendantNodesAndSelf())
            .Any(
                IsGotoCaseOrDefault);

    private static bool IsGotoCaseOrDefault(
        SyntaxNode node)
        => node is GotoStatementSyntax
            && (node
                .IsKind(
                    SyntaxKind.GotoCaseStatement)
                || node
                    .IsKind(
                        SyntaxKind.GotoDefaultStatement));

    private bool IsExhaustive(
        SwitchStatementSyntax switchStatement)
    {
        if (HasDefaultLabel(
            switchStatement))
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
            .SelectMany(
                section => section
                    .Labels)
            .Any(
                label => label is DefaultSwitchLabelSyntax);

    // Only unguarded constant labels count: a `when` guard does not unconditionally cover
    // its value.
    private bool CoversEveryEnumMember(
        SwitchStatementSyntax switchStatement)
    {
        if (_model
                .GetTypeInfo(
                    switchStatement
                        .Expression)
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
                        label
                            .Value)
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
            .SelectMany(
                section => section
                    .Labels)
            .OfType<CaseSwitchLabelSyntax>();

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

    private static bool SameLvalue(
        ExpressionSyntax first,
        ExpressionSyntax second)
        => SyntaxFactory
            .AreEquivalent(
                first
                    .WithoutTrivia(),
                second
                    .WithoutTrivia());

    private static SwitchExpressionSyntax BuildSwitchExpression(
        IReadOnlyList<(SwitchSectionSyntax Section, ExpressionSyntax Value)> arms,
        SwitchStatementSyntax switchStatement)
    {
        var expressionArms
            = arms
                .Select(
                    arm => BuildArm(
                        arm
                            .Section,
                        arm
                            .Value));

        return SwitchExpression(
            switchStatement
                .Expression
                .WithoutTrivia(),
            SeparatedList(
                expressionArms));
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
                    switchLabelSyntax
                        .GetLeadingTrivia()),
            WhenClauseFor(
                switchLabelSyntax),
            value
                .WithoutTrivia());
    }

    private static PatternSyntax PatternFor(
        SwitchLabelSyntax label)
        => label switch
        {
            CasePatternSwitchLabelSyntax patternLabel => patternLabel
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
}
