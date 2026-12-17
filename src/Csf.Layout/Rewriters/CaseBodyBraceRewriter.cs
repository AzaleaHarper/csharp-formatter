using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Wraps the statements of every switch section in a <see cref="BlockSyntax"/>, hoisting a
/// local the sections share above the switch where that provably changes nothing, and
/// otherwise leaving the switch bare (spec § 5).
/// </summary>
/// <remarks>
/// <para>
/// The sections of a switch share one scope, so a local, <c>const</c>, local function,
/// label or expression variable declared at the top level of one section is visible to
/// every other section and to every case label. Braces would make it section-private: the
/// code stops compiling (CS0103, CS0159) or, worse, the other use binds to a field or method
/// of the same name and the program silently changes. A name declared in a nested block,
/// loop, <c>using</c>, <c>fixed</c> or <c>catch</c> header, lambda or switch-expression arm
/// has a scope of its own, which the braces do not touch.
/// </para>
/// <para>
/// A shared local is hoisted only where syntax (or the binding recorded by
/// <see cref="NotRefStructAnnotationKind"/>) proves the split sound: a ref struct changes its
/// escape scope when declared apart from its value, an array initializer and a
/// <c>stackalloc</c> are legal only in a declaration, and a name used elsewhere in the block
/// would be captured by the wider scope. Moving only the declaration keeps side-effect order
/// and definite assignment. <see cref="Visitors.SwitchStatementVisitor"/> renders the rare
/// bare body directly.
/// </para>
/// </remarks>
public sealed class CaseBodyBraceRewriter
    : CSharpSyntaxRewriter
{
    /// <summary>
    /// The annotation the semantic pipeline puts on a local declared directly in a switch
    /// section when binding proves its named type is not a ref struct. Without it a named
    /// type never splits: a ref struct declared apart from its value takes a wider escape
    /// scope, and a narrower value then no longer fits (CS8352).
    /// </summary>
    public const string NotRefStructAnnotationKind
        = "csf:not-ref-struct";

    /// <summary>
    /// True when the tree holds a local only binding can clear for a split: the cheap test
    /// that decides whether <see cref="MarkLocalsSafeToSplit"/> is worth a semantic model.
    /// </summary>
    public static bool HasLocalsToProve(
        SyntaxNode root)
        => LocalsToProve(
            root)
            .Any();

    /// <summary>
    /// Annotates with <see cref="NotRefStructAnnotationKind"/> every section-level local whose
    /// type <paramref name="model"/>, bound to <paramref name="root"/>'s tree, proves is not a
    /// ref struct.
    /// </summary>
    public static SyntaxNode MarkLocalsSafeToSplit(
        SemanticModel model,
        SyntaxNode root)
    {
        var provablyNotRefStruct
            = LocalsToProve(
                root)
                .Where(
                    local => model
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
                    (_, rewritten) => rewritten
                        .WithAdditionalAnnotations(
                            new SyntaxAnnotation(
                                NotRefStructAnnotationKind)));
    }

    private static IEnumerable<LocalDeclarationStatementSyntax> LocalsToProve(
        SyntaxNode root)
        => root
            .DescendantNodes()
            .OfType<SwitchSectionSyntax>()
            .SelectMany(
                section => section
                    .Statements)
            .OfType<LocalDeclarationStatementSyntax>()
            .Where(
                local => !local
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
                    node
                        .Statements));
    }

    public override SyntaxNode? VisitSwitchSection(
        SwitchSectionSyntax node)
    {
        node
            = (SwitchSectionSyntax)base
                .VisitSwitchSection(
                    node)!;

        // A local hoisted into a section would join the outer switch's shared scope,
        // which reaches sections this call cannot see.
        return node
            .WithStatements(
                RewriteStatementList(
                    false,
                    node
                        .Statements));
    }

    // A statement list is the only place a switch sits beside the siblings hoisting
    // needs, so every switch is handled here rather than in VisitSwitchStatement.
    private static SyntaxList<StatementSyntax> RewriteStatementList(
        bool hoistingAllowed,
        SyntaxList<StatementSyntax> statements)
    {
        List<StatementSyntax> rebuilt
            = new(
                statements
                    .Count);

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

    // A null siblings list means hoisting is not allowed here.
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
            return [
                @switch
            ];
        }

        return Hoist(
            hoistable,
            @switch);
    }

    // Purely syntactic: any simple name with the same text counts as a use, a member
    // access included, which only ever errs towards caution.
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

            foreach (var name in SwitchScopeNames(
                declaringSection))
            {
                if (shared
                    .Contains(
                        name))
                {
                    continue;
                }

                var usedOutside
                    = declaringSection
                        .Labels
                        .Any(
                            label => Mentions(
                                name,
                                label))
                        || @switch
                            .Sections
                            .Where(
                                (_, index) => index != declaringIndex)
                            .Any(
                                section => Mentions(
                                    name,
                                    section));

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
                simpleName => simpleName.Identifier.ValueText == name);

    // Null when any shared name cannot move, so the switch stays bare.
    private static List<LocalDeclarationStatementSyntax>? HoistableDeclarations(
        List<string> sharedNames,
        SyntaxList<StatementSyntax> siblings,
        SwitchStatementSyntax @switch)
    {
        List<LocalDeclarationStatementSyntax> declarations
            = [];

        foreach (var name in sharedNames)
        {
            if (AppearsOutsideSwitchBlock(
                name,
                siblings,
                @switch))
            {
                return null; // the wider scope would capture what that name means there
            }

            var declaration
                = SoleDeclarationOf(
                    name,
                    @switch);

            if (declaration is null
                || !CanSplit(
                    declaration))
            {
                return null;
            }

            declarations
                .Add(
                    declaration);
        }

        return declarations;
    }

    // The rest of the block, the switch expression and the case labels are where a
    // hoisted local would newly be in scope.
    private static bool AppearsOutsideSwitchBlock(
        string name,
        SyntaxList<StatementSyntax> siblings,
        SwitchStatementSyntax @switch)
        => siblings
            .Cast<SyntaxNode>()
            .Append(
                @switch
                    .Expression)
            .Concat(
                @switch
                    .Sections
                    .SelectMany(
                        section => section
                            .Labels))
            .SelectMany(
                node => node
                    .DescendantTokens())
            .Any(
                token => token
                    .IsKind(
                        SyntaxKind.IdentifierToken)
                    && token.ValueText == name);

    // Null when the name comes from anything but a local declaration, or from more than
    // one place.
    private static LocalDeclarationStatementSyntax? SoleDeclarationOf(
        string name,
        SwitchStatementSyntax @switch)
    {
        LocalDeclarationStatementSyntax? found
            = null;

        foreach (var statement in @switch
            .Sections
            .SelectMany(
                section => section
                    .Statements))
        {
            if (statement is LocalDeclarationStatementSyntax local
                && local
                    .Declaration
                    .Variables
                    .Any(
                        variable => variable.Identifier.ValueText == name))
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

            if (declared
                .Contains(
                    name))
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
                    labeled
                        .Statement);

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
                    expressionStatement
                        .Expression,
                    names);

                break;
            }
            case ReturnStatementSyntax returnStatement:
            {
                AddExpressionVariables(
                    returnStatement
                        .Expression,
                    names);

                break;
            }
            case ThrowStatementSyntax throwStatement:
            {
                AddExpressionVariables(
                    throwStatement
                        .Expression,
                    names);

                break;
            }
            case YieldStatementSyntax yieldStatement:
            {
                AddExpressionVariables(
                    yieldStatement
                        .Expression,
                    names);

                break;
            }
            case IfStatementSyntax ifStatement:
            {
                AddExpressionVariables(
                    ifStatement
                        .Condition,
                    names);

                break;
            }
            case LockStatementSyntax lockStatement:
            {
                AddExpressionVariables(
                    lockStatement
                        .Expression,
                    names);

                break;
            }
            case SwitchStatementSyntax switchStatement:
            {
                AddExpressionVariables(
                    switchStatement
                        .Expression,
                    names);

                break;
            }
        }
    }

    // Lambdas, anonymous methods and switch-expression arms keep their designations in
    // scopes of their own. Every other designation counts, which errs towards caution: a
    // designation is never hoisted, so a name too many only leaves a switch bare.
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
                        node => node is not (AnonymousFunctionExpressionSyntax
                            or SwitchExpressionArmSyntax))
                    .OfType<SingleVariableDesignationSyntax>()
                    .Select(
                        designation => designation
                            .Identifier
                            .ValueText));
    }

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

    private static bool IsProvenNotRefStruct(
        LocalDeclarationStatementSyntax declaration)
        => CannotBeRefStruct(
            declaration
                .Declaration
                .Type)
            || declaration
                .HasAnnotations(
                    NotRefStructAnnotationKind);

    // A plain name may be a ref struct (`Span<int>`), and `var` and `ref` types never split.
    private static bool CannotBeRefStruct(
        TypeSyntax type)
        => type is PredefinedTypeSyntax
            or ArrayTypeSyntax
            or PointerTypeSyntax
            or FunctionPointerTypeSyntax
            or NullableTypeSyntax
            or TupleTypeSyntax;

    // An array initializer is not an expression and a `stackalloc` is legal only in a
    // declaration, so neither can move to an assignment.
    private static bool HasSplittableInitializer(
        VariableDeclaratorSyntax variable)
        => variable
            .Initializer
            ?.Value is not InitializerExpressionSyntax
            && !variable
                .DescendantNodes()
                .Any(
                    node => node is StackAllocArrayCreationExpressionSyntax
                        or ImplicitStackAllocArrayCreationExpressionSyntax);

    private static IEnumerable<StatementSyntax> Hoist(
        List<LocalDeclarationStatementSyntax> hoistable,
        SwitchStatementSyntax @switch)
    {
        var switchStatementSyntax
            = @switch
                .ReplaceNodes(
                    hoistable,
                    (original, _) => DemoteOrigin(
                        original));

        foreach (LocalDeclarationStatementSyntax declaration in hoistable)
        {
            yield return HoistedDeclaration(
                declaration);
        }

        yield return WrapAllSections(
            switchStatementSyntax);
    }

    // An empty statement stands in for a declaration-only origin;
    // RedundantEmptyStatementRewriter removes it later in the pipeline.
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
        if (IsAlreadySingleBlock(
            section))
        {
            return section;
        }

        List<StatementSyntax> statements =
        [
            ..section
                .Statements
                .Where(
                    statement => statement is not EmptyStatementSyntax)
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
        => section
            .Statements is [
            BlockSyntax
        ];
}
