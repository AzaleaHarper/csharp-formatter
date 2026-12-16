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
/// CORRECTNESS GUARD: the sections of a switch statement share ONE scope, the
/// switch block. A name that a section's statements declare into it is visible
/// to every other section and to every case label, <c>when</c> clauses included:
/// a local (<c>const</c> included), a local function, a label, and an expression
/// variable (a pattern or <c>out var</c> designation) at the top level of an
/// expression statement, a local's initializer, an <c>if</c> condition, a
/// <c>return</c>, <c>throw</c>, <c>yield return</c> or <c>lock</c> expression or a
/// nested switch's own expression. Bracing the section would make such a name
/// section-private: the code stops compiling (CS0103, CS0159), or, worse, the
/// other use now binds to a field or method of the same name and the program
/// silently does something else. A name declared in a nested block, a loop, a
/// <c>using</c>, <c>fixed</c> or <c>catch</c> header, an embedded statement, a
/// lambda or a switch-expression arm has a scope of its own, which the braces do
/// not touch. Each rule was measured against the compiler; the tests hold one
/// case per rule.
/// </para>
/// <para>
/// HYBRID HOISTING: when a switch DOES need its shared scope, the rewriter lifts
/// the shared locals above the switch so every section can still be braced, but
/// only where syntax alone proves the split sound: each shared name is declared
/// by one single-variable local declaration directly in a section, whose explicit
/// type cannot be a ref struct (a predefined, array, pointer, function-pointer,
/// nullable or tuple type, or a named type that binding cleared: see
/// <see cref="NotRefStructAnnotationKind"/>; a ref struct such as
/// <c>Span&lt;int&gt;</c> changes its escape scope when split), with no modifier (<c>const</c>,
/// <c>scoped</c>), no array initializer and no <c>stackalloc</c>; the switch sits in
/// a block; and the name appears nowhere else in that block nor in the switch's
/// own expression and labels, so the wider scope captures nothing. The local then
/// becomes a bare <c>Type name;</c> immediately before the switch and its origin a
/// plain assignment (or nothing, when it had no initializer). Moving only the
/// declaration keeps side-effect order and definite assignment. Otherwise the
/// whole switch is left untouched (bare case bodies);
/// <see cref="Visitors.SwitchStatementVisitor"/> renders the rare bare body
/// directly, a documented, correctness-driven exception to spec § 4.3.
/// </para>
/// </summary>
public sealed class CaseBodyBraceRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>
    /// The annotation the semantic pipeline puts on a local declared directly in a
    /// switch section when binding proves that its named type is not a ref struct.
    /// Such a declaration splits into <c>Type name;</c> plus an assignment without
    /// changing what compiles, so the hoist may take it. Without the annotation (no
    /// semantic model, an unresolved type, a type parameter, a ref struct) a named
    /// type never splits: a ref struct's split declaration takes a wider escape scope,
    /// and a narrower value then no longer fits (CS8352).
    /// </summary>
    public const string NotRefStructAnnotationKind
        = "csf:not-ref-struct";

    /// <summary>
    /// True when <paramref name="root"/> holds a local declared directly in a switch
    /// section whose named type only binding can clear for a split — the cheap,
    /// syntactic test that decides whether <see cref="MarkLocalsSafeToSplit"/> is worth
    /// a semantic model.
    /// </summary>
    public static bool HasLocalsToProve(
        SyntaxNode root)
        => LocalsToProve(
            root)
            .Any();

    /// <summary>
    /// Marks every local from <see cref="HasLocalsToProve"/> whose type
    /// <paramref name="model"/> binds to something that is not a ref struct with
    /// <see cref="NotRefStructAnnotationKind"/>. <paramref name="model"/> must be bound
    /// to <paramref name="root"/>'s tree.
    /// </summary>
    public static SyntaxNode MarkLocalsSafeToSplit(
        SemanticModel model,
        SyntaxNode root)
    {
        var provablyNotRefStruct
            = LocalsToProve(
                root)
                .Where(
                    local =>
                        model
                            .GetTypeInfo(
                                local
                                    .Declaration
                                    .Type)
                            .Type is
                        {
                            IsRefLikeType: false,
                            TypeKind: not (TypeKind.Error
                                or TypeKind.TypeParameter)
                        })
                .ToList();

        return provablyNotRefStruct.Count == 0
            ? root
            : root
                .ReplaceNodes(
                    provablyNotRefStruct,
                    (_, rewritten) =>
                        rewritten
                            .WithAdditionalAnnotations(
                                new SyntaxAnnotation(
                                    NotRefStructAnnotationKind)));
    }

    private static IEnumerable<LocalDeclarationStatementSyntax> LocalsToProve(
        SyntaxNode root)
        => root
            .DescendantNodes()
            .OfType<SwitchSectionSyntax>()
            .SelectMany(section => section.Statements)
            .OfType<LocalDeclarationStatementSyntax>()
            .Where(
                local =>
                    !local
                        .Declaration
                        .Type
                        .IsVar
                    && !CannotBeRefStruct(
                        local
                            .Declaration
                            .Type));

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
                    true,
                    node.Statements));
    }

    public override SyntaxNode? VisitSwitchSection(
        SwitchSectionSyntax node)
    {
        node
            = (SwitchSectionSyntax)base
                .VisitSwitchSection(
                    node)!;

        // A local hoisted into a section would join the OUTER switch's shared scope,
        // which reaches sections this rewriter cannot see from here: never hoist into one.
        return node
            .WithStatements(
                RewriteStatementList(
                    false,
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
        bool hoistingAllowed,
        SyntaxList<StatementSyntax> statements)
    {
        List<StatementSyntax> rebuilt
            = new(
                statements.Count);

        for (
            var index = 0;
            index < statements.Count;
            index++)
        {
            if (statements[index] is SwitchStatementSyntax @switch)
            {
                rebuilt
                    .AddRange(
                        BraceSwitch(
                            hoistingAllowed
                                ? statements
                                    .RemoveAt(
                                        index)
                                : null,
                            @switch));

                continue;
            }

            rebuilt
                .Add(
                    statements[index]);
        }

        return SyntaxFactory
            .List(
                rebuilt);
    }

    /// <summary>
    /// Produces the statements that replace <paramref name="switch"/>: either the
    /// switch alone (braced, or left bare when hoisting can't save it), or a run of
    /// hoisted declarations followed by the fully-braced switch.
    /// <paramref name="siblings"/> is the rest of the enclosing block, or
    /// <c>null</c> where hoisting is not allowed.
    /// </summary>
    private static IEnumerable<StatementSyntax> BraceSwitch(
        SyntaxList<StatementSyntax>? siblings,
        SwitchStatementSyntax @switch)
    {
        var sharedNames
            = SharedNames(
                @switch);

        if (sharedNames.Count == 0)
        {
            return [
                WrapAllSections(
                    @switch)
            ];
        }

        var hoistable
            = siblings is { } enclosing
                ? HoistableDeclarations(
                    sharedNames,
                    enclosing,
                    @switch)
                : null;

        if (hoistable is null)
        {
            // A shared name cannot move — leave the switch bare.
            return [
                @switch
            ];
        }

        return Hoist(
            hoistable,
            @switch);
    }

    /// <summary>
    /// The names that a section's statements declare into the switch block and that
    /// something outside those statements uses: another section, or any case label
    /// (the declaring section's own labels included). Braces would hide them.
    /// Purely syntactic: a use is any simple name with the same text, so a member
    /// access of that name counts as well, which only ever errs towards caution.
    /// </summary>
    private static List<string> SharedNames(
        SwitchStatementSyntax @switch)
    {
        List<string> shared
            = [];

        for (
            var declaringIndex = 0;
            declaringIndex < @switch.Sections.Count;
            declaringIndex++)
        {
            var declaringSection
                = @switch
                    .Sections[declaringIndex];

            foreach (var name in SwitchScopeNames(declaringSection))
            {
                if (shared.Contains(name))
                {
                    continue;
                }

                var usedOutside
                    = declaringSection
                        .Labels
                        .Any(label => Mentions(name, label))
                        || @switch
                            .Sections
                            .Where((_, index) => index != declaringIndex)
                            .Any(section => Mentions(name, section));

                if (usedOutside)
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
    /// The names a section's statements declare into the switch block, in source
    /// order. See the class summary for the forms; nothing nested deeper counts.
    /// </summary>
    private static List<string> SwitchScopeNames(
        SwitchSectionSyntax section)
    {
        List<string> names
            = [];

        foreach (var statement in section
                .Statements)
        {
            AddSwitchScopeNames(
                names,
                statement);
        }

        return names;
    }

    private static bool Mentions(
        string name,
        SyntaxNode node)
        => node
            .DescendantNodesAndSelf()
            .OfType<SimpleNameSyntax>()
            .Any(
                simpleName =>
                    simpleName.Identifier.ValueText == name);

    /// <summary>
    /// The local declarations to hoist for <paramref name="sharedNames"/> when every
    /// one of them can move; <c>null</c> when any cannot (so the caller leaves the
    /// switch bare).
    /// </summary>
    private static List<LocalDeclarationStatementSyntax>? HoistableDeclarations(
        List<string> sharedNames,
        SyntaxList<StatementSyntax> siblings,
        SwitchStatementSyntax @switch)
    {
        List<LocalDeclarationStatementSyntax> declarations
            = [];

        foreach (var name in sharedNames)
        {
            if (AppearsOutsideSwitchBlock(name, siblings, @switch))
            {
                return null; // the wider scope would capture what that name means there
            }

            var declaration
                = SoleDeclarationOf(
                    name,
                    @switch);

            if (declaration is null
                || !CanSplit(declaration))
            {
                return null;
            }

            declarations
                .Add(
                    declaration);
        }

        return declarations;
    }

    /// <summary>
    /// True when <paramref name="name"/> occurs, as any identifier (a use or a
    /// declaration), where a hoisted local of that name would newly be in scope: the
    /// rest of the enclosing block, the switch's own expression or a case label.
    /// </summary>
    private static bool AppearsOutsideSwitchBlock(
        string name,
        SyntaxList<StatementSyntax> siblings,
        SwitchStatementSyntax @switch)
        => siblings
            .Cast<SyntaxNode>()
            .Append(
                @switch.Expression)
            .Concat(
                @switch
                    .Sections
                    .SelectMany(section => section.Labels))
            .SelectMany(node => node.DescendantTokens())
            .Any(
                token =>
                    token
                        .IsKind(
                            SyntaxKind.IdentifierToken)
                    && token.ValueText == name);

    /// <summary>
    /// The one local declaration statement, directly in a section, that declares
    /// <paramref name="name"/>; <c>null</c> when the name comes from anything else in
    /// the switch block (a local function, a label, an expression variable) or from
    /// more than one place.
    /// </summary>
    private static LocalDeclarationStatementSyntax? SoleDeclarationOf(
        string name,
        SwitchStatementSyntax @switch)
    {
        LocalDeclarationStatementSyntax? found
            = null;

        foreach (var statement in @switch
                .Sections
                .SelectMany(section => section.Statements))
        {
            if (statement is LocalDeclarationStatementSyntax local
                && local
                    .Declaration
                    .Variables
                    .Any(
                        variable =>
                            variable.Identifier.ValueText == name))
            {
                if (found is not null)
                {
                    return null;
                }

                found
                    = local;

                continue;
            }

            List<string> declared
                = [];

            AddSwitchScopeNames(
                declared,
                statement);

            if (declared.Contains(name))
            {
                return null;
            }
        }

        return found;
    }

    private static void AddSwitchScopeNames(
        List<string> names,
        StatementSyntax statement)
    {
        switch (statement)
        {
            case LabeledStatementSyntax labeled:
            {
                names
                    .Add(
                        labeled
                            .Identifier
                            .ValueText);

                AddSwitchScopeNames(
                    names,
                    labeled.Statement);

                break;
            }
            case LocalDeclarationStatementSyntax local:
            {
                foreach (var variable in local
                        .Declaration
                        .Variables)
                {
                    names
                        .Add(
                            variable
                                .Identifier
                                .ValueText);

                    AddExpressionVariables(
                        variable
                            .Initializer
                            ?.Value,
                        names);
                }

                break;
            }
            case LocalFunctionStatementSyntax localFunction:
            {
                names
                    .Add(
                        localFunction
                            .Identifier
                            .ValueText);

                break;
            }
            case ExpressionStatementSyntax expressionStatement:
            {
                AddExpressionVariables(
                    expressionStatement.Expression,
                    names);

                break;
            }
            case ReturnStatementSyntax returnStatement:
            {
                AddExpressionVariables(
                    returnStatement.Expression,
                    names);

                break;
            }
            case ThrowStatementSyntax throwStatement:
            {
                AddExpressionVariables(
                    throwStatement.Expression,
                    names);

                break;
            }
            case YieldStatementSyntax yieldStatement:
            {
                AddExpressionVariables(
                    yieldStatement.Expression,
                    names);

                break;
            }
            case IfStatementSyntax ifStatement:
            {
                AddExpressionVariables(
                    ifStatement.Condition,
                    names);

                break;
            }
            case LockStatementSyntax lockStatement:
            {
                AddExpressionVariables(
                    lockStatement.Expression,
                    names);

                break;
            }
            case SwitchStatementSyntax switchStatement:
            {
                AddExpressionVariables(
                    switchStatement.Expression,
                    names);

                break;
            }
        }
    }

    /// <summary>
    /// The pattern and <c>out var</c> designations of an expression, skipping
    /// lambdas, anonymous methods and switch-expression arms, whose own scopes keep
    /// them. Every other designation counts, which errs towards caution: a
    /// designation is never hoisted, so a name too many only leaves a switch bare.
    /// </summary>
    private static void AddExpressionVariables(
        ExpressionSyntax? expression,
        List<string> names)
    {
        if (expression is null)
        {
            return;
        }

        names
            .AddRange(
                expression
                    .DescendantNodesAndSelf(
                        node =>
                            node is not (AnonymousFunctionExpressionSyntax
                                or SwitchExpressionArmSyntax))
                    .OfType<SingleVariableDesignationSyntax>()
                    .Select(
                        designation =>
                            designation
                                .Identifier
                                .ValueText));
    }

    /// <summary>
    /// True when a local declaration can become <c>Type name;</c> plus an assignment
    /// without changing what compiles: one variable, no modifier (<c>const</c>,
    /// <c>scoped</c>), no <c>using</c>, a type that cannot be a ref struct (by its
    /// syntax, or by binding: <see cref="NotRefStructAnnotationKind"/>), and an
    /// initializer that is neither an array initializer (not an expression) nor holds
    /// a <c>stackalloc</c> (allowed only in a declaration).
    /// </summary>
    private static bool CanSplit(
        LocalDeclarationStatementSyntax declaration)
        => declaration.Modifiers.Count == 0
            && declaration
                .UsingKeyword
                .IsKind(
                    SyntaxKind.None)
            && declaration
                .Declaration
                .Variables is [
                { } variable
            ]
            && IsProvenNotRefStruct(
                declaration)
            && HasSplittableInitializer(
                variable);

    // The declared type is not a ref struct: by its syntax, or by binding
    // (NotRefStructAnnotationKind).
    private static bool IsProvenNotRefStruct(
        LocalDeclarationStatementSyntax declaration)
        => CannotBeRefStruct(
            declaration
                .Declaration
                .Type)
            || declaration
                .HasAnnotations(
                    NotRefStructAnnotationKind);

    /// <summary>
    /// True for type syntax that cannot name a ref struct: the predefined types and
    /// the array, pointer, function-pointer, nullable and tuple forms. A plain name
    /// may be one (<c>Span&lt;int&gt;</c>), and <c>var</c> and <c>ref</c> types never
    /// split.
    /// </summary>
    private static bool CannotBeRefStruct(
        TypeSyntax type)
        => type is PredefinedTypeSyntax
            or ArrayTypeSyntax
            or PointerTypeSyntax
            or FunctionPointerTypeSyntax
            or NullableTypeSyntax
            or TupleTypeSyntax;

    // The initializer can move to an assignment: neither an array initializer (not an
    // expression) nor holding a `stackalloc` (allowed only in a declaration).
    private static bool HasSplittableInitializer(
        VariableDeclaratorSyntax variable)
        => variable
            .Initializer
            ?.Value is not InitializerExpressionSyntax
            && !variable
                .DescendantNodes()
                .Any(
                    node =>
                        node is StackAllocArrayCreationExpressionSyntax
                            or ImplicitStackAllocArrayCreationExpressionSyntax);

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
        var switchStatementSyntax
            = @switch
                .ReplaceNodes(
                    hoistable,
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
