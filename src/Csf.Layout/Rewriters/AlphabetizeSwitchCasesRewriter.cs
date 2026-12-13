using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises switch case labels / switch-expression arms, with <c>default:</c>
/// and the <c>_</c> discard arm pinned last. Spec § 4.12. Reordering is only safe
/// when every case is a mutually-exclusive constant — a switch containing pattern
/// labels, <c>when</c> guards, <c>goto case</c> / <c>goto default</c>, or a bare-name
/// label is left alone, since first-match order would otherwise be observable.
/// </summary>
public sealed class AlphabetizeSwitchCasesRewriter
    : CSharpSyntaxRewriter
{
    private static bool CanReorderArms(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
        => arms.Count >= 2
            && arms
                .All(
                    arm =>
                        arm
                            .WhenClause is null
                        && arm
                            .Pattern switch
                        {
                            ConstantPatternSyntax constantPattern =>
                                IsOrderIndependent(
                                    constantPattern.Expression),
                            DiscardPatternSyntax => true,
                            _ => false,
                        });

    // A bare name may be a type, and a base type sorted ahead of its subtype subsumes it (CS8510).
    private static bool IsOrderIndependent(
        ExpressionSyntax constant)
        => constant is not SimpleNameSyntax;

    private static bool CanReorderSections(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        if (sections.Count < 2)
        {
            return false;
        }

        return sections
            .All(
                section =>
                    section
                        .Labels
                        .All(
                            label =>
                                label is DefaultSwitchLabelSyntax
                                || label is CaseSwitchLabelSyntax caseLabel
                                    && IsOrderIndependent(
                                        caseLabel.Value))
                    && !HasGotoCaseOrDefault(
                        section));
    }

    private static bool HasGotoCaseOrDefault(
        SwitchSectionSyntax section)
        => section
            .DescendantNodes()
            .OfType<GotoStatementSyntax>()
            .Any(
                gotoStatement =>
                    !gotoStatement
                        .CaseOrDefaultKeyword
                        .IsKind(
                            SyntaxKind.None));

    private static bool GroupContainsDefault(
        IEnumerable<SwitchSectionSyntax> group)
        => group
            .Any(
                section =>
                    section
                        .Labels
                        .Any(label => label is DefaultSwitchLabelSyntax));

    private static string SectionSortKey(
        SwitchSectionSyntax section)
        => section
            .Labels[0] is CaseSwitchLabelSyntax caseLabel
            ? caseLabel
                .Value
                .ToString()
            : string.Empty;

    private static SeparatedSyntaxList<SwitchExpressionArmSyntax> SortArms(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
    {
        var sorted
            = arms
                .OrderBy(arm => arm.Pattern is DiscardPatternSyntax)
                .ThenBy(
                    arm =>
                        arm
                            .Pattern
                            .ToString(),
                    StringComparer.Ordinal)
                .ToArray();

        // Keep every separator (and its trivia) at its original slot; swap only
        // the arm nodes. Even slots are nodes, odd slots are separators.
        var syntaxNodeOrTokenList
            = arms
                .GetWithSeparators();

        List<SyntaxNodeOrToken> rebuilt
            = new(
                syntaxNodeOrTokenList.Count);

        for (
            int slot = 0;
            slot < syntaxNodeOrTokenList.Count;
            slot++)
        {
            rebuilt
                .Add(
                    slot % 2
                        == 0
                        ? sorted[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory
            .SeparatedList<SwitchExpressionArmSyntax>(
                rebuilt);
    }

    private static List<SwitchSectionSyntax> SortSections(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        // An empty-body section falls through to the next, so consecutive empty
        // sections plus their terminating section move together as one group.
        List<List<SwitchSectionSyntax>> groups
            = new();

        List<SwitchSectionSyntax> current
            = new();

        foreach (SwitchSectionSyntax section in sections)
        {
            current
                .Add(
                    section);

            if (section.Statements.Count > 0)
            {
                groups
                    .Add(
                        current);

                current
                    = [];
            }
        }

        if (current.Count > 0)
        {
            groups
                .Add(
                    current);
        }

        return groups
            .OrderBy(
                GroupContainsDefault)
            .ThenBy(
                group => SectionSortKey(group[0]),
                StringComparer.Ordinal)
            .SelectMany(group => group)
            .ToList();
    }

    public override SyntaxNode? VisitSwitchExpression(
        SwitchExpressionSyntax node)
    {
        node
            = (SwitchExpressionSyntax)base
                .VisitSwitchExpression(
                    node)!;

        return CanReorderArms(
            node.Arms)
            && !ConditionalDirectives
                .Spans(
                    node)
            ? node
                .WithArms(
                    SortArms(
                        node.Arms))
            : node;
    }

    public override SyntaxNode? VisitSwitchStatement(
        SwitchStatementSyntax node)
    {
        node
            = (SwitchStatementSyntax)base
                .VisitSwitchStatement(
                    node)!;

        return CanReorderSections(
            node.Sections)
            && !ConditionalDirectives
                .Spans(
                    node)
            ? node
                .WithSections(
                    SyntaxFactory
                        .List(
                            SortSections(
                                node.Sections)))
            : node;
    }
}
