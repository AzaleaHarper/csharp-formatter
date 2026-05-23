using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises switch case labels / switch-expression arms, with <c>default:</c>
/// and the <c>_</c> discard arm pinned last. Spec § 4.12. Reordering is only safe
/// when every case is a mutually-exclusive constant — a switch containing pattern
/// labels, <c>when</c> guards, or <c>goto case</c> / <c>goto default</c> is left
/// alone, since first-match order would otherwise be observable.
/// </summary>
public sealed class AlphabetizeSwitchCasesRewriter
    : CSharpSyntaxRewriter
{
    private static bool CanReorderArms(
        SeparatedSyntaxList<SwitchExpressionArmSyntax> arms)
        => arms.Count >= 2
            && arms
                .All(arm => arm.WhenClause is null && arm.Pattern is ConstantPatternSyntax or DiscardPatternSyntax);

    private static bool CanReorderSections(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        if (sections.Count < 2)
        {
            return false;
        }

        return sections
            .All(section => section.Labels.All(label => label is not CasePatternSwitchLabelSyntax) && !HasGotoCaseOrDefault(section));
    }

    private static bool HasGotoCaseOrDefault(
        SwitchSectionSyntax section)
        => section
            .DescendantNodes()
            .OfType<GotoStatementSyntax>()
            .Any(gotoStatement => !gotoStatement.CaseOrDefaultKeyword.IsKind(SyntaxKind.None));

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

        var rebuilt
            = new List<SyntaxNodeOrToken>(
                syntaxNodeOrTokenList
                    .Count);

        for (
            int slot = 0;
            slot < syntaxNodeOrTokenList.Count;
            slot++)
        {
            rebuilt
                .Add(
                    slot % 2 == 0
                        ? sorted[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory.SeparatedList<SwitchExpressionArmSyntax>(
            rebuilt);
    }

    private static List<SwitchSectionSyntax> SortSections(
        SyntaxList<SwitchSectionSyntax> sections)
    {
        // An empty-body section falls through to the next, so consecutive empty
        // sections plus their terminating section move together as one group.
        var groups
            = new List<List<SwitchSectionSyntax>>();

        var current
            = new List<SwitchSectionSyntax>();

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

    // A switch whose arms/sections straddle a conditional #if/#else/#endif directive
    // cannot be reordered: csf parses one branch, so reordering the arms it sees
    // corrupts the directive and the OTHER branch's arms produce a duplicate or
    // unreachable pattern (Polly RetryHelper, CS8510). Leave such a switch alone.
    private static bool SpansConditionalDirective(
        SyntaxNode node)
        => node
            .DescendantTrivia()
            .Any(trivia => trivia.Kind()is SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia);

    public override SyntaxNode? VisitSwitchExpression(
        SwitchExpressionSyntax node)
    {
        node
            = (SwitchExpressionSyntax)base
                .VisitSwitchExpression(
                    node)!;

        return CanReorderArms(node.Arms) && !SpansConditionalDirective(node)
            ? node
                .WithArms(
                    SortArms(
                        node
                            .Arms))
            : node;
    }

    public override SyntaxNode? VisitSwitchStatement(
        SwitchStatementSyntax node)
    {
        node
            = (SwitchStatementSyntax)base
                .VisitSwitchStatement(
                    node)!;

        return CanReorderSections(node.Sections) && !SpansConditionalDirective(node)
            ? node
                .WithSections(
                    SyntaxFactory.List(
                        SortSections(
                            node
                                .Sections)))
            : node;
    }
}
