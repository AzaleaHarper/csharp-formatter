using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the statement list of every <see cref="SwitchSectionSyntax"/> in a
/// <see cref="BlockSyntax"/> so each case body is brace-delimited. Spec § 4.3
/// ("always wrap case body in { }"). A section that is already exactly one block
/// is left untouched.
/// <para>
/// CORRECTNESS GUARD: C# switch sections share ONE declaration space — a local
/// declared in one section is legally visible in every later section. Wrapping
/// each section in its own <c>{ }</c> would make such a local section-private and
/// produce CS0103 (uncompilable). Before wrapping, this rewriter runs a purely
/// syntactic cross-section-scope check; if any local declared in one section is
/// referenced from a different section, the WHOLE switch is left untouched (bare
/// case bodies). <see cref="Visitors.SwitchStatementVisitor"/> renders the rare
/// bare body directly — a documented, correctness-driven exception to spec § 4.3.
/// </para>
/// </summary>
public sealed class CaseBodyBraceRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitSwitchStatement(SwitchStatementSyntax node)
    {
        node = (SwitchStatementSyntax)base.VisitSwitchStatement(node)!;
        if (HasCrossSectionScope(node))
        {
            // Leave the whole switch bare — wrapping would break name resolution.
            return node;
        }
        return node.WithSections(SyntaxFactory.List(node.Sections.Select(WrapSection)));
    }

    private static SwitchSectionSyntax WrapSection(SwitchSectionSyntax section)
    {
        if (IsAlreadySingleBlock(section))
        {
            return section;
        }
        if (section.Statements.Count == 0)
        {
            return section; // shared-label group; the body lives on a later section
        }
        return section.WithStatements(
            SyntaxFactory.SingletonList<StatementSyntax>(
                SyntaxFactory.Block(section.Statements)));
    }

    /// <summary>
    /// True when a local variable declared in one switch section is referenced from
    /// a different section — meaning the switch relies on the shared declaration
    /// space and per-section braces would break it. Purely syntactic: it inspects
    /// only the section's OWN statements, never nested switches (those are handled
    /// by their own <see cref="VisitSwitchStatement"/> recursion).
    /// </summary>
    private static bool HasCrossSectionScope(SwitchStatementSyntax @switch)
    {
        var sectionLocals = @switch.Sections
            .Select(DeclaredLocalNames)
            .ToList();

        for (var declaringIndex = 0; declaringIndex < sectionLocals.Count; declaringIndex++)
        {
            if (LocalIsReferencedFromAnotherSection(@switch, sectionLocals, declaringIndex))
            {
                return true;
            }
        }
        return false;
    }

    private static bool LocalIsReferencedFromAnotherSection(
        SwitchStatementSyntax @switch,
        List<HashSet<string>> sectionLocals,
        int declaringIndex)
    {
        var declaredNames = sectionLocals[declaringIndex];
        if (declaredNames.Count == 0)
        {
            return false;
        }
        for (var referencingIndex = 0; referencingIndex < @switch.Sections.Count; referencingIndex++)
        {
            if (referencingIndex == declaringIndex)
            {
                continue;
            }
            if (SectionReferencesAnyName(@switch.Sections[referencingIndex], declaredNames))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Collects the names of locals declared directly in a section's statements:
    /// <see cref="LocalDeclarationStatementSyntax"/> variables plus pattern-form
    /// declarations (<c>is</c> patterns, <c>out var</c>, deconstruction) anywhere
    /// in the section's expressions. Nested switch sections are excluded so their
    /// locals aren't mistaken for this switch's.
    /// </summary>
    private static HashSet<string> DeclaredLocalNames(SwitchSectionSyntax section)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in section.Statements.SelectMany(
            statement => statement.DescendantNodesAndSelf(NotNestedSwitch)))
        {
            CollectDeclaredNames(node, names);
        }
        return names;
    }

    private static void CollectDeclaredNames(SyntaxNode node, HashSet<string> names)
    {
        switch (node)
        {
            case LocalDeclarationStatementSyntax local:
                AddVariableNames(local.Declaration, names);
                break;
            case DeclarationPatternSyntax declarationPattern:
                AddDesignationNames(declarationPattern.Designation, names);
                break;
            case VarPatternSyntax varPattern:
                AddDesignationNames(varPattern.Designation, names);
                break;
            case DeclarationExpressionSyntax declarationExpression:
                AddDesignationNames(declarationExpression.Designation, names);
                break;
            case ForEachStatementSyntax forEach:
                names.Add(forEach.Identifier.ValueText);
                break;
        }
    }

    private static void AddVariableNames(VariableDeclarationSyntax declaration, HashSet<string> names)
    {
        foreach (var variable in declaration.Variables)
        {
            names.Add(variable.Identifier.ValueText);
        }
    }

    private static void AddDesignationNames(VariableDesignationSyntax designation, HashSet<string> names)
    {
        switch (designation)
        {
            case SingleVariableDesignationSyntax single:
                names.Add(single.Identifier.ValueText);
                break;
            case ParenthesizedVariableDesignationSyntax parenthesized:
                foreach (var nested in parenthesized.Variables)
                {
                    AddDesignationNames(nested, names);
                }
                break;
        }
    }

    /// <summary>
    /// True when any <see cref="IdentifierNameSyntax"/> anywhere in the section
    /// (including nested switches — a reference is a reference wherever it sits)
    /// matches one of <paramref name="names"/>.
    /// </summary>
    private static bool SectionReferencesAnyName(SwitchSectionSyntax section, HashSet<string> names)
        => section.Statements
            .SelectMany(statement => statement.DescendantNodes())
            .OfType<IdentifierNameSyntax>()
            .Any(identifier => names.Contains(identifier.Identifier.ValueText));

    /// <summary>
    /// Predicate for <c>DescendantNodesAndSelf</c>: do not descend into nested
    /// switch statements. Their sections own a separate declaration space and are
    /// rewritten independently by this rewriter's recursion, so their locals must
    /// not be mistaken for this switch's.
    /// </summary>
    private static bool NotNestedSwitch(SyntaxNode node)
        => node is not SwitchStatementSyntax;

    private static bool IsAlreadySingleBlock(SwitchSectionSyntax section)
        => section.Statements is [BlockSyntax];
}
