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
/// produce CS0103 (uncompilable).
/// </para>
/// <para>
/// HYBRID HOISTING: when a switch DOES have cross-section scope, this rewriter
/// first tries to lift the shared declarations above the switch so every section
/// can still be braced. A shared local is <em>hoistable</em> only when it is
/// declared by a single-variable, explicitly-typed
/// <see cref="LocalDeclarationStatementSyntax"/> (never <c>var</c>, never a
/// multi-variable declaration, never a pattern / out-var / <c>foreach</c>
/// designation). If EVERY shared local is hoistable, each is emitted as a bare
/// <c>Type name;</c> statement immediately before the switch and its origin
/// declaration is rewritten to a plain assignment (or deleted when it had no
/// initializer); the switch then no longer has cross-section scope and every
/// section is braced. Moving only the declaration — not the initializer —
/// preserves side-effect ordering and definite-assignment, so the result still
/// compiles. If ANY shared local is not hoistable, the whole switch is left
/// untouched (bare case bodies); <see cref="Visitors.SwitchStatementVisitor"/>
/// renders the rare bare body directly — a documented, correctness-driven
/// exception to spec § 4.3.
/// </para>
/// </summary>
public sealed class CaseBodyBraceRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        node
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        return node
            .WithStatements(
                RewriteStatementList(
                    node.Statements));
    }

    public override SyntaxNode? VisitSwitchSection(
        SwitchSectionSyntax node)
    {
        node
            = (SwitchSectionSyntax)base
                .VisitSwitchSection(
                    node)!;

        return node
            .WithStatements(
                RewriteStatementList(
                    node.Statements));
    }

    /// <summary>
    /// Rebuilds a statement list, replacing any child <see cref="SwitchStatementSyntax"/>
    /// with its braced form — splicing in hoisted declarations as preceding siblings
    /// when hybrid hoisting applies. Statement lists are the only place a switch can
    /// legally sit alongside the siblings hoisting needs, so all switch handling
    /// happens here rather than in <c>VisitSwitchStatement</c>.
    /// </summary>
    private static SyntaxList<StatementSyntax> RewriteStatementList(
        SyntaxList<StatementSyntax> statements)
    {
        List<StatementSyntax> rebuilt
            = new(
                statements.Count);

        foreach (StatementSyntax statement in statements)
        {
            if (statement is SwitchStatementSyntax @switch)
            {
                rebuilt
                    .AddRange(
                        BraceSwitch(
                            @switch));

                continue;
            }

            rebuilt
                .Add(
                    statement);
        }

        return SyntaxFactory
            .List(
                rebuilt);
    }

    /// <summary>
    /// Produces the statements that replace <paramref name="switch"/>: either the
    /// switch alone (braced, or left bare when hoisting can't save it), or a run of
    /// hoisted declarations followed by the fully-braced switch.
    /// </summary>
    private static IEnumerable<StatementSyntax> BraceSwitch(
        SwitchStatementSyntax @switch)
    {
        if (!HasCrossSectionScope(
            @switch))
        {
            return [
                WrapAllSections(
                    @switch)
            ];
        }

        var hoistable
            = HoistableSharedDeclarations(
                @switch);

        if (hoistable is null)
        {
            // A shared local is not hoistable — leave the switch bare.
            return [
                @switch
            ];
        }

        return Hoist(
            hoistable,
            @switch);
    }

    /// <summary>
    /// True when a local variable declared in one switch section is referenced from
    /// a different section — meaning the switch relies on the shared declaration
    /// space and per-section braces would break it. Purely syntactic.
    /// </summary>
    private static bool HasCrossSectionScope(
        SwitchStatementSyntax @switch)
        => SharedCrossSectionNames(@switch).Count > 0;

    /// <summary>
    /// The shared cross-section declarations of <paramref name="switch"/> when ALL of
    /// them are hoistable; <c>null</c> when any is not (so the caller falls back to a
    /// bare switch).
    /// </summary>
    private static List<LocalDeclarationStatementSyntax>? HoistableSharedDeclarations(
        SwitchStatementSyntax @switch)
    {
        var sharedNames
            = SharedCrossSectionNames(
                @switch);

        List<LocalDeclarationStatementSyntax> hoistable
            = new();

        foreach (string name in sharedNames)
        {
            var localDeclarationStatementSyntax
                = HoistableDeclarationOf(
                    name,
                    @switch);

            if (localDeclarationStatementSyntax is null)
            {
                return null;
            }

            hoistable
                .Add(
                    localDeclarationStatementSyntax);
        }

        return hoistable;
    }

    /// <summary>
    /// Names of locals declared in one section and referenced from another — the set
    /// hoisting must relocate to make per-section braces legal.
    /// </summary>
    private static HashSet<string> SharedCrossSectionNames(
        SwitchStatementSyntax @switch)
    {
        var sectionLocals
            = @switch
                .Sections
                .Select(
                    DeclaredLocalNames)
                .ToList();

        HashSet<string> shared
            = new(
                StringComparer.Ordinal);

        for (
            var declaringIndex = 0;
            declaringIndex < sectionLocals.Count;
            declaringIndex++)
        {
            foreach (string name in sectionLocals[declaringIndex])
            {
                if (NameIsReferencedFromAnotherSection(
                    declaringIndex,
                    name,
                    @switch))
                {
                    shared
                        .Add(
                            name);
                }
            }
        }

        return shared;
    }

    /// <summary>
    /// Collects the names of locals declared directly in a section's statements:
    /// <see cref="LocalDeclarationStatementSyntax"/> variables plus pattern-form
    /// declarations (<c>is</c> patterns, <c>out var</c>, deconstruction) anywhere
    /// in the section's expressions. Nested switch sections are excluded so their
    /// locals aren't mistaken for this switch's.
    /// </summary>
    private static HashSet<string> DeclaredLocalNames(
        SwitchSectionSyntax section)
    {
        HashSet<string> names
            = new(
                StringComparer.Ordinal);

        foreach (var node in section
                .Statements
                .SelectMany(
                    statement =>
                        statement
                            .DescendantNodesAndSelf(
                                NotNestedSwitch)))
        {
            CollectDeclaredNames(
                names,
                node);
        }

        return names;
    }

    private static void CollectDeclaredNames(
        HashSet<string> names,
        SyntaxNode node)
    {
        switch (node)
        {
            case LocalDeclarationStatementSyntax local:
            {
                AddVariableNames(
                    local.Declaration,
                    names);

                break;
            }
            case DeclarationPatternSyntax declarationPattern:
            {
                AddDesignationNames(
                    declarationPattern.Designation,
                    names);

                break;
            }
            case VarPatternSyntax varPattern:
            {
                AddDesignationNames(
                    varPattern.Designation,
                    names);

                break;
            }
            case DeclarationExpressionSyntax declarationExpression:
            {
                AddDesignationNames(
                    declarationExpression.Designation,
                    names);

                break;
            }
            case ForEachStatementSyntax forEach:
            {
                names
                    .Add(
                        forEach
                            .Identifier
                            .ValueText);

                break;
            }
        }
    }

    private static bool NameIsReferencedFromAnotherSection(
        int declaringIndex,
        string name,
        SwitchStatementSyntax @switch)
    {
        for (
            var referencingIndex = 0;
            referencingIndex < @switch.Sections.Count;
            referencingIndex++)
        {
            if (referencingIndex == declaringIndex)
            {
                continue;
            }

            if (SectionReferencesAnyName(
                [
                    name
                ],
                @switch
                    .Sections[referencingIndex]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when any <see cref="IdentifierNameSyntax"/> anywhere in the section
    /// (including nested switches — a reference is a reference wherever it sits)
    /// matches one of <paramref name="names"/>.
    /// </summary>
    private static bool SectionReferencesAnyName(
        HashSet<string> names,
        SwitchSectionSyntax section)
        => section
            .Statements
            .SelectMany(statement => statement.DescendantNodes())
            .OfType<IdentifierNameSyntax>()
            .Any(identifier => names.Contains(identifier.Identifier.ValueText));

    /// <summary>
    /// The single explicitly-typed <see cref="LocalDeclarationStatementSyntax"/> that
    /// declares <paramref name="name"/>, or <c>null</c> when the name is declared by a
    /// non-hoistable form (<c>var</c>, multi-variable declaration, pattern / out-var /
    /// <c>foreach</c> designation) or by more than one statement.
    /// </summary>
    private static LocalDeclarationStatementSyntax? HoistableDeclarationOf(
        string name,
        SwitchStatementSyntax @switch)
    {
        LocalDeclarationStatementSyntax? localDeclarationStatementSyntax
            = null;

        foreach (SwitchSectionSyntax section in @switch
                .Sections)
        {
            foreach (SyntaxNode node in section
                    .Statements
                    .SelectMany(
                        statement =>
                            statement
                                .DescendantNodesAndSelf(
                                    NotNestedSwitch)))
            {
                if (DeclaresNameNonHoistably(name, node))
                {
                    return null;
                }

                if (node is LocalDeclarationStatementSyntax local
                    && IsHoistableDeclarationOf(local, name))
                {
                    if (localDeclarationStatementSyntax is not null)
                    {
                        return null; // declared in two places — not a clean single hoist
                    }

                    localDeclarationStatementSyntax
                        = local;
                }
            }
        }

        return localDeclarationStatementSyntax;
    }

    /// <summary>
    /// Predicate for <c>DescendantNodesAndSelf</c>: do not descend into nested
    /// switch statements. Their sections own a separate declaration space and are
    /// rewritten independently by this rewriter's recursion, so their locals must
    /// not be mistaken for this switch's.
    /// </summary>
    private static bool NotNestedSwitch(
        SyntaxNode node)
        => node is not SwitchStatementSyntax;

    /// <summary>
    /// True when <paramref name="node"/> introduces <paramref name="name"/> via a form
    /// that cannot be hoisted: a pattern designation, an out-var, a <c>foreach</c>
    /// identifier, or a <c>var</c> / multi-variable local declaration.
    /// </summary>
    private static bool DeclaresNameNonHoistably(
        string name,
        SyntaxNode node)
    {
        switch (node)
        {
            case LocalDeclarationStatementSyntax local:
            {
                var isMultiOrVar
                    = local.Declaration.Variables.Count > 1
                        || local
                            .Declaration
                            .Type
                            .IsVar;

                return isMultiOrVar
                    && DeclarationNames(
                        local.Declaration)
                        .Contains(
                            name);
            }
            case DeclarationPatternSyntax declarationPattern:
            {
                return DesignationNames(
                    declarationPattern.Designation)
                    .Contains(
                        name);
            }
            case VarPatternSyntax varPattern:
            {
                return DesignationNames(
                    varPattern.Designation)
                    .Contains(
                        name);
            }
            case DeclarationExpressionSyntax declarationExpression:
            {
                return DesignationNames(
                    declarationExpression.Designation)
                    .Contains(
                        name);
            }
            case ForEachStatementSyntax forEach:
            {
                return forEach.Identifier.ValueText == name;
            }
            default:
            {
                return false;
            }
        }
    }

    private static HashSet<string> DeclarationNames(
        VariableDeclarationSyntax declaration)
    {
        HashSet<string> names
            = new(
                StringComparer.Ordinal);

        AddVariableNames(
            declaration,
            names);

        return names;
    }

    private static void AddVariableNames(
        VariableDeclarationSyntax declaration,
        HashSet<string> names)
    {
        foreach (var variable in declaration
                .Variables)
        {
            names
                .Add(
                    variable
                        .Identifier
                        .ValueText);
        }
    }

    private static HashSet<string> DesignationNames(
        VariableDesignationSyntax designation)
    {
        HashSet<string> names
            = new(
                StringComparer.Ordinal);

        AddDesignationNames(
            designation,
            names);

        return names;
    }

    private static void AddDesignationNames(
        VariableDesignationSyntax designation,
        HashSet<string> names)
    {
        switch (designation)
        {
            case SingleVariableDesignationSyntax single:
            {
                names
                    .Add(
                        single
                            .Identifier
                            .ValueText);

                break;
            }
            case ParenthesizedVariableDesignationSyntax parenthesized:
            {
                foreach (var nested in parenthesized
                        .Variables)
                {
                    AddDesignationNames(
                        nested,
                        names);
                }

                break;
            }
        }
    }

    private static bool IsHoistableDeclarationOf(
        LocalDeclarationStatementSyntax local,
        string name)
        => local
            .Declaration
            .Variables is [
            { } declarator
        ]
            && declarator.Identifier.ValueText == name
            && !local
                .Declaration
                .Type
                .IsVar;

    /// <summary>
    /// Lifts each hoistable shared declaration to a bare <c>Type name;</c> statement
    /// before the switch, rewrites each origin declaration to an assignment (or drops
    /// it when initializer-less), then braces every section of the now
    /// cross-section-free switch.
    /// </summary>
    private static IEnumerable<StatementSyntax> Hoist(
        List<LocalDeclarationStatementSyntax> hoistable,
        SwitchStatementSyntax @switch)
    {
        HashSet<LocalDeclarationStatementSyntax> origins
            = new(
                hoistable);

        var switchStatementSyntax
            = @switch
                .ReplaceNodes(
                    origins,
                    (original, _) => DemoteOrigin(original));

        foreach (LocalDeclarationStatementSyntax declaration in hoistable)
        {
            yield return HoistedDeclaration(declaration);
        }

        yield return WrapAllSections(switchStatementSyntax);
    }

    /// <summary>
    /// The replacement for an origin declaration once its type has moved above the
    /// switch: an assignment statement when it had an initializer, or an empty
    /// statement (effectively deleted) when it was declaration-only.
    /// </summary>
    private static StatementSyntax DemoteOrigin(
        SyntaxNode origin)
    {
        var localDeclarationStatementSyntax
            = (LocalDeclarationStatementSyntax)origin;

        var variableDeclaratorSyntax
            = localDeclarationStatementSyntax
                .Declaration
                .Variables[0];

        if (variableDeclaratorSyntax
                .Initializer is null)
        {
            return SyntaxFactory
                .EmptyStatement()
                .WithTriviaFrom(
                    localDeclarationStatementSyntax);
        }

        return SyntaxFactory
            .ExpressionStatement(
                SyntaxFactory
                    .AssignmentExpression(
                        SyntaxKind.SimpleAssignmentExpression,
                        SyntaxFactory
                            .IdentifierName(
                                variableDeclaratorSyntax
                                    .Identifier
                                    .WithoutTrivia()),
                        variableDeclaratorSyntax
                            .Initializer
                            .Value))
            .WithTriviaFrom(
                localDeclarationStatementSyntax);
    }

    /// <summary>
    /// The bare declaration that goes above the switch: <c>Type name;</c> with the
    /// initializer stripped.
    /// </summary>
    private static LocalDeclarationStatementSyntax HoistedDeclaration(
        LocalDeclarationStatementSyntax declaration)
    {
        var variableDeclaratorSyntax
            = declaration
                .Declaration
                .Variables[0];

        return SyntaxFactory
            .LocalDeclarationStatement(
                SyntaxFactory
                    .VariableDeclaration(
                        declaration
                            .Declaration
                            .Type
                            .WithoutTrivia(),
                        SyntaxFactory
                            .SingletonSeparatedList(
                                SyntaxFactory
                                    .VariableDeclarator(
                                        variableDeclaratorSyntax
                                            .Identifier
                                            .WithoutTrivia()))));
    }

    private static SwitchStatementSyntax WrapAllSections(
        SwitchStatementSyntax @switch)
        => @switch
            .WithSections(
                SyntaxFactory
                    .List(
                        @switch
                            .Sections
                            .Select(
                                WrapSection)));

    private static SwitchSectionSyntax WrapSection(
        SwitchSectionSyntax section)
    {
        if (IsAlreadySingleBlock(section))
        {
            return section;
        }

        List<StatementSyntax> statements =
        [
            ..section
                .Statements
                .Where(statement => statement is not EmptyStatementSyntax)
        ];

        if (statements.Count == 0)
        {
            return section; // shared-label group, or every statement was a hoisted-away decl
        }

        return section
            .WithStatements(
                SyntaxFactory
                    .SingletonList<StatementSyntax>(
                        SyntaxFactory
                            .Block(
                                statements)));
    }

    private static bool IsAlreadySingleBlock(
        SwitchSectionSyntax section)
        => section.Statements is [BlockSyntax];
}
