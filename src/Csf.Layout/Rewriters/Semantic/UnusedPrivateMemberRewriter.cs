using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a private field or method the compiler proves unused across the whole project
/// compilation (spec § 12): a field reported <c>CS0169</c> or <c>CS0414</c>, a method the
/// reachability walk of <see cref="CompilationUsageIndex"/> finds no live path to. It is the
/// one rule that deletes code on the strength of a cross-file verdict.
/// </summary>
/// <remarks>
/// <para>
/// csf's compilation is best-effort, so absence of a usage is not proof of non-usage: an
/// unloaded project, an unresolved reference, reflection or an inactive <c>#if</c> can hide
/// one. Every gate exists to turn "looks unused" into positive proof on a complete picture:
/// the workspace must have loaded fully sound (single-file mode never removes), the file must
/// bind without an error (otherwise csf's view diverges from the real build), and a member
/// carrying any attribute, named in disabled <c>#if</c> text, or equal to a string literal
/// anywhere in the run (reflection by name) is kept. Each of these is a safe false negative.
/// </para>
/// <para>
/// Removal is decided on the original tree, where the model's diagnostic spans line up, and
/// the traversal merely drops nodes whose span is in the dead sets.
/// </para>
/// <para>
/// Removing a dead method can expose a field read only by that method as newly dead; a
/// single pass would keep it and a second run would remove it, so <c>--check</c> would flag
/// the first run's output. <see cref="Visit"/> therefore iterates <see cref="RemoveOnePass"/>
/// to a fixed point, rebinding a fresh compilation after each productive pass. A cascade
/// across two partial files may still take two runs, since each visit rewrites one file.
/// </para>
/// <para>
/// A multi-targeting project removes nothing. A member is removable only when it is dead
/// under every framework's compilation, but this rule's signals (whole-compilation
/// diagnostics and the reachability walk over every tree) are paid per file, so folding them
/// over every framework model multiplies that cost by the framework count on every file,
/// which is prohibitive on a large project. A kept member is a missed cleanup, never a break.
/// </para>
/// </remarks>
internal sealed class UnusedPrivateMemberRewriter
    : CSharpSyntaxRewriter
{
    // Backstop only: each productive pass strictly shrinks the member set, so a real cascade
    // converges in two or three passes.
    private const int MaxFixpointIterations
        = 16;

    // A dead CS0414 field's in-file assignment statements; the field's own initializer is not
    // here, it goes with the declarator.
    private HashSet<TextSpan> _deadAssignmentStatementSpans
        = [];

    private HashSet<TextSpan> _deadMethodNameSpans
        = [];

    // False only when the workspace pre-pass (ProjectDeadCandidateAnalysis) proved the file holds
    // no candidate; the pre-pass set is a superset of what the rule would touch, so skipping the
    // whole-compilation work for such a file loses nothing.
    private readonly bool _hasDeadMemberCandidates;

    private readonly bool _isProjectMultiTfm;

    private readonly bool _isWorkspaceFullySound;

    private readonly SemanticModel _model;

    // Directive trivia rescued from removed members, waiting for the next surviving token: a
    // `#region` whose `#endregion` sits on a later member must survive the removal or the pairing
    // breaks (CS1038) and the round-trip guard leaves the file unformatted. Always drained within
    // the pass, since a member is followed by at least its type's close brace.
    private readonly List<SyntaxTrivia> _pendingRelocatedDirectives
        = [];

    // Deferred because it walks every tree of every compilation of the run; null outside a
    // workspace.
    private readonly Func<IReadOnlySet<string>?>? _stringValuesOfTheRun;

    private HashSet<TextSpan> _unusedFieldNameSpans
        = [];

    public UnusedPrivateMemberRewriter(
        SemanticModel model,
        bool workspaceFullySound)
        : this(
            [
                model
            ],
            workspaceFullySound) { }

    /// <param name="models">
    /// Element 0 is the primary bound model, the one every decision uses; any further element is
    /// this file's model in another framework compilation and serves only to show that the
    /// project is multi-targeting.
    /// </param>
    public UnusedPrivateMemberRewriter(
        IReadOnlyList<SemanticModel> models,
        bool workspaceFullySound,
        bool fileHasDeadMemberCandidates = true,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                models);

        if (models.Count == 0)
        {
            throw new ArgumentException(
                """At least one semantic model is required (element 0 is the primary bound model).""",
                nameof(models));
        }

        _model
            = models[0];

        _hasDeadMemberCandidates
            = fileHasDeadMemberCandidates;

        _isProjectMultiTfm
            = models.Count > 1;

        _isWorkspaceFullySound
            = workspaceFullySound;

        _stringValuesOfTheRun
            = stringValuesOfTheRun;
    }

    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (node is not CompilationUnitSyntax compilationUnit)
        {
            return base
                .Visit(
                    node);
        }

        if (!_hasDeadMemberCandidates)
        {
            return compilationUnit;
        }

        // Enforced here and not in the per-pass floor: RemoveToFixpoint rebuilds the rewriter
        // with a single model each iteration, which would lose the multi-targeting flag.
        if (_isProjectMultiTfm)
        {
            return compilationUnit;
        }

        return RemoveToFixpoint(
            compilationUnit,
            _model,
            _stringValuesOfTheRun,
            _isWorkspaceFullySound);
    }

    // A fresh rewriter per iteration: the span sets are per tree and _model is readonly. The
    // per-iteration rewriters default _hasDeadMemberCandidates to true, which is right: the driver
    // is entered only after the top-level short-circuit passed and iterates only after a
    // productive pass.
    private static CompilationUnitSyntax RemoveToFixpoint(
        CompilationUnitSyntax compilationUnit,
        SemanticModel initialModel,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun,
        bool workspaceFullySound)
    {
        var currentUnit
            = compilationUnit;

        var semanticModel
            = initialModel;

        for (
            var iteration = 0;
            iteration < MaxFixpointIterations;
            iteration++)
        {
            var reducedUnit
                = new UnusedPrivateMemberRewriter(
                    [
                        semanticModel
                    ],
                    workspaceFullySound,
                    stringValuesOfTheRun: stringValuesOfTheRun)
                    .RemoveOnePass(
                        currentUnit);

            if (ReferenceEquals(
                reducedUnit,
                currentUnit))
            {
                return currentUnit;
            }

            (
                semanticModel,
                currentUnit)
                = Rebind(
                    semanticModel,
                    reducedUnit);
        }

        FixpointCapReached();

        return currentUnit;
    }

    // Returns the same reference when nothing is removed; that is the driver's stop signal.
    private CompilationUnitSyntax RemoveOnePass(
        CompilationUnitSyntax compilationUnit)
    {
        if (IsRemovalUnsafeForFile())
        {
            return compilationUnit;
        }

        _unusedFieldNameSpans
            = DiagnosticDeclaratorSpansInThisTree(
                "CS0169");

        var cs0414CandidateSpans
            = DiagnosticDeclaratorSpansInThisTree(
                "CS0414");

        // The cheap syntactic method check comes first so that a file with nothing to remove
        // never requests the whole-compilation reachability index.
        if (_unusedFieldNameSpans.Count == 0
            && cs0414CandidateSpans.Count == 0
            && !HasPrivateMethodDeclaration(
                compilationUnit))
        {
            return compilationUnit;
        }

        CollectRemovableCs0414Fields(
            compilationUnit,
            cs0414CandidateSpans);

        CollectDeadMethods(
            compilationUnit);

        if (IsNothingToRemove())
        {
            return compilationUnit;
        }

        return (CompilationUnitSyntax)base
            .Visit(
                compilationUnit);
    }

    private bool IsRemovalUnsafeForFile()
        => !_isWorkspaceFullySound
            || UnusedMemberSafety
                .HasErrors(
                    _model);

    // Compilation.GetDiagnostics, not the per-tree model's: the verdict must see every tree, so
    // that a field used only by a sibling or generated partial is not flagged.
    private HashSet<TextSpan> DiagnosticDeclaratorSpansInThisTree(
        string id)
        => _model
            .Compilation
            .GetDiagnostics()
            .Where(
                diagnostic => IsCsDiagnosticInThisTree(
                    diagnostic,
                    id))
            .Select(
                diagnostic => diagnostic
                    .Location
                    .SourceSpan)
            .ToHashSet();

    private bool IsCsDiagnosticInThisTree(
        Diagnostic diagnostic,
        string id)
        => diagnostic.Id == id
            && diagnostic.Location.SourceTree == _model.SyntaxTree;

    private static bool HasPrivateMethodDeclaration(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Any(
                MethodMightBePrivate);

    // A method with no explicit modifier defaults to private, so only an explicit wider
    // accessibility rules one out without binding.
    private static bool MethodMightBePrivate(
        MethodDeclarationSyntax method)
        => !method
            .Modifiers
            .Any(
                modifier => modifier
                    .Kind() is SyntaxKind.PublicKeyword
                        or SyntaxKind.InternalKeyword
                        or SyntaxKind.ProtectedKeyword);

    private void CollectRemovableCs0414Fields(
        CompilationUnitSyntax compilationUnit,
        HashSet<TextSpan> cs0414CandidateSpans)
    {
        foreach (var declarator in Cs0414Declarators(
            compilationUnit,
            cs0414CandidateSpans))
        {
            TryCollectRemovableCs0414Field(
                declarator);
        }
    }

    private static IEnumerable<VariableDeclaratorSyntax> Cs0414Declarators(
        CompilationUnitSyntax compilationUnit,
        HashSet<TextSpan> cs0414CandidateSpans)
        => compilationUnit
            .DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Where(
                declarator => cs0414CandidateSpans
                    .Contains(
                        declarator
                            .Identifier
                            .Span));

    private void TryCollectRemovableCs0414Field(
        VariableDeclaratorSyntax declarator)
    {
        if (_model
                .GetDeclaredSymbol(
                    declarator) is not IFieldSymbol fieldSymbol)
        {
            return;
        }

        if (!PassesPerMemberFloor(
            declarator
                .Identifier
                .ValueText,
            fieldSymbol))
        {
            return;
        }

        if (WouldOrphanAPrimaryConstructorParameter(
            declarator))
        {
            return;
        }

        if (!UnusedMemberSafety
            .AllAssignmentsInDeclaringFile(
                fieldSymbol,
                _model))
        {
            return;
        }

        if (RemovableAssignmentStatementSpans(
                fieldSymbol) is not { } assignmentStatementSpans)
        {
            return;
        }

        _unusedFieldNameSpans
            .Add(
                declarator
                    .Identifier
                    .Span);

        _deadAssignmentStatementSpans
            .UnionWith(
                assignmentStatementSpans);
    }

    // Null when any write is not removable: a field is removed whole or not at all.
    private HashSet<TextSpan>? RemovableAssignmentStatementSpans(
        IFieldSymbol fieldSymbol)
    {
        HashSet<TextSpan> statementSpans
            = new();

        if (!InitializerIsRemovable(
            fieldSymbol))
        {
            return null;
        }

        foreach (var assignment in InThisTreeAssignmentsTo(
            fieldSymbol))
        {
            if (!AssignmentIsRemovableStatement(
                assignment))
            {
                return null;
            }

            statementSpans
                .Add(
                    assignment
                        .Parent!
                        .Span);
        }

        return statementSpans;
    }

    private bool InitializerIsRemovable(
        IFieldSymbol fieldSymbol)
        => FieldInitializer(
            fieldSymbol) is not { } initializer
            || UnusedMemberSafety
                .IsSideEffectFree(
                    initializer
                        .Value,
                    _model);

    private static EqualsValueClauseSyntax? FieldInitializer(
        IFieldSymbol fieldSymbol)
        => fieldSymbol
            .DeclaringSyntaxReferences
            .Select(
                syntaxReference => syntaxReference
                    .GetSyntax())
            .OfType<VariableDeclaratorSyntax>()
            .Select(
                variableDeclarator => variableDeclarator
                    .Initializer)
            .FirstOrDefault(
                initializer => initializer is not null);

    // Only simple `=` can reach a removable field: a compound assignment reads the field, so
    // CS0414 never fires for one.
    private IEnumerable<AssignmentExpressionSyntax> InThisTreeAssignmentsTo(
        IFieldSymbol fieldSymbol)
        => _model
            .SyntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Where(
                assignment => AssignmentTargetsField(
                    assignment,
                    fieldSymbol));

    private bool AssignmentTargetsField(
        AssignmentExpressionSyntax assignment,
        IFieldSymbol fieldSymbol)
        => _model
            .GetSymbolInfo(
                assignment
                    .Left)
            .Symbol is IFieldSymbol boundField
            && SymbolEqualityComparer
                .Default
                .Equals(
                    boundField
                        .OriginalDefinition,
                    fieldSymbol
                        .OriginalDefinition);

    // The statement must sit directly in a block: dropping the braceless body of a control
    // statement would hand its parent a null statement slot, and dropping a switch section's
    // statement would silently delete it.
    private bool AssignmentIsRemovableStatement(
        AssignmentExpressionSyntax assignment)
        => assignment
            .Parent is ExpressionStatementSyntax
        {
            Parent: BlockSyntax
        }
            && UnusedMemberSafety
                .IsSideEffectFree(
                    assignment
                        .Right,
                    _model);

    private void CollectDeadMethods(
        CompilationUnitSyntax compilationUnit)
    {
        var compilationUsageIndex
            = UsageIndex();

        foreach (var method in compilationUnit
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>())
        {
            TryCollectDeadMethod(
                compilationUsageIndex,
                method);
        }
    }

    private void TryCollectDeadMethod(
        CompilationUsageIndex compilationUsageIndex,
        MethodDeclarationSyntax method)
    {
        if (_model
                .GetDeclaredSymbol(
                    method) is not { } methodSymbol)
        {
            return;
        }

        if (compilationUsageIndex
            .IsLive(
                methodSymbol))
        {
            return;
        }

        if (!PassesPerMemberFloor(
            method
                .Identifier
                .ValueText,
            methodSymbol))
        {
            return;
        }

        if (WouldOrphanAPrimaryConstructorParameter(
            method))
        {
            return;
        }

        _deadMethodNameSpans
            .Add(
                method
                    .Identifier
                    .Span);
    }

    // A member body can hold the last reference to a primary-constructor parameter (the only
    // constructor parameters in scope there); this rewriter cannot remove parameters, so the
    // removal would surface CS9113, a build break under warnings-as-errors. A field orphaned the
    // same way is not vetoed: the fixed-point driver removes it.
    private bool WouldOrphanAPrimaryConstructorParameter(
        SyntaxNode candidate)
    {
        foreach (var identifier in candidate
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>())
        {
            if (_model
                    .GetSymbolInfo(
                        identifier)
                    .Symbol is not IParameterSymbol parameter)
            {
                continue;
            }

            if (parameter
                    .ContainingSymbol is not IMethodSymbol
                {
                    MethodKind: MethodKind.Constructor
                })
            {
                continue;
            }

            if (!ParameterIsReferencedOutside(
                candidate,
                parameter))
            {
                return true;
            }
        }

        return false;
    }

    private bool ParameterIsReferencedOutside(
        SyntaxNode candidate,
        IParameterSymbol parameter)
    {
        foreach (var identifier in candidate
            .SyntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>())
        {
            if (candidate
                .Span
                .Contains(
                    identifier
                        .Span))
            {
                continue;
            }

            if (!string
                .Equals(
                    identifier
                        .Identifier
                        .ValueText,
                    parameter
                        .Name,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (SymbolEqualityComparer
                .Default
                .Equals(
                    _model
                        .GetSymbolInfo(
                            identifier)
                        .Symbol,
                    parameter))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsNothingToRemove()
        => _unusedFieldNameSpans.Count == 0
            && _deadAssignmentStatementSpans.Count == 0
            && _deadMethodNameSpans.Count == 0;

    // The rewritten unit goes back into a tree with the stale tree's options and path
    // (TreeOrigin) and replaces it in the same Compilation; the caller must go on with the
    // returned unit, the one the model is bound to. The new compilation gets a fresh usage index,
    // as the dead set must reflect the reduced trees.
    private static (SemanticModel Model, CompilationUnitSyntax Unit) Rebind(
        SemanticModel model,
        CompilationUnitSyntax rewrittenUnit)
    {
        var unit
            = TreeOrigin
                .Restore(
                    model
                        .SyntaxTree,
                    rewrittenUnit);

        return (
            model
                .Compilation
                .ReplaceSyntaxTree(
                    model
                        .SyntaxTree,
                    unit
                        .SyntaxTree)
                .GetSemanticModel(
                    unit
                        .SyntaxTree),
            unit);
    }

    // Debug-only: Csf.Layout has no logging facility and stderr noise is the wrong channel.
    private static void FixpointCapReached()
        => System
            .Diagnostics
            .Debug
            .WriteLine(
                $"UnusedPrivateMemberRewriter: removal did not converge within {MaxFixpointIterations} iterations; returning the current tree.");

    public override SyntaxNode? VisitExpressionStatement(
        ExpressionStatementSyntax node)
    {
        if (_deadAssignmentStatementSpans
            .Contains(
                node
                    .Span)
            && TryStashRelocatableDirectives(
                node))
        {
            return null;
        }

        return base
            .VisitExpressionStatement(
                node);
    }

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
    {
        // A field has nothing inner for a sibling pass to rewrite, so the survivors are taken
        // from the original declarators without visiting them.
        var deadDeclarators
            = node
                .Declaration
                .Variables
                .Where(
                    IsRemovableDeadDeclarator)
                .ToList();

        if (deadDeclarators.Count == 0)
        {
            // Returning without token descent would let pending directives drift past this field.
            return WithPendingRelocatedDirectives(
                node);
        }

        if (deadDeclarators.Count == node.Declaration.Variables.Count
            && TryStashRelocatableDirectives(
                node))
        {
            return null;
        }

        if (deadDeclarators.Count == node.Declaration.Variables.Count)
        {
            return WithPendingRelocatedDirectives(
                node);
        }

        // Unreachable in production: SplitVariableDeclarationRewriter runs before the semantic
        // pipeline, so every field seen here has one declarator.
        return WithPendingRelocatedDirectives(
            FieldWithOnlySurvivors(
                deadDeclarators,
                node));
    }

    private bool IsRemovableDeadDeclarator(
        VariableDeclaratorSyntax declarator)
    {
        if (!_unusedFieldNameSpans
            .Contains(
                declarator
                    .Identifier
                    .Span))
        {
            return false;
        }

        return _model
            .GetDeclaredSymbol(
                declarator) is IFieldSymbol fieldSymbol
            && PassesPerMemberFloor(
                declarator
                    .Identifier
                    .ValueText,
                fieldSymbol);
    }

    private bool PassesPerMemberFloor(
        string identifierText,
        ISymbol member)
    {
        if (!UnusedMemberSafety
            .IsRemovableShape(
                member,
                _model))
        {
            return false;
        }

        if (UnusedMemberSafety
            .IsProtectedByAttribute(
                member))
        {
            return false;
        }

        // A string equal to the name may reach the member by reflection (`GetField("_secret")`),
        // and inactive #if text that names it may use it; the usage index already anchors such a
        // method, so this check matters for fields.
        if (UsageIndex()
            .IsNamedByAString(
                identifierText))
        {
            return false;
        }

        return !UsageIndex()
            .IsNamedInDisabledText(
                identifierText);
    }

    private CompilationUsageIndex UsageIndex()
        => CompilationUsageIndex
            .ForCompilation(
                _model
                    .Compilation,
                _stringValuesOfTheRun
                    ?.Invoke());

    // For a node returned without token descent, which VisitToken would otherwise miss.
    private TNode WithPendingRelocatedDirectives<TNode>(
        TNode node)
        where TNode : SyntaxNode
    {
        if (_pendingRelocatedDirectives.Count == 0)
        {
            return node;
        }

        var relocated
            = node
                .WithLeadingTrivia(
                    _pendingRelocatedDirectives
                        .Concat(
                            node
                                .GetLeadingTrivia()));

        _pendingRelocatedDirectives
            .Clear();

        return relocated;
    }

    private static FieldDeclarationSyntax FieldWithOnlySurvivors(
        IReadOnlyCollection<VariableDeclaratorSyntax> deadDeclarators,
        FieldDeclarationSyntax node)
    {
        var survivors
            = node
                .Declaration
                .Variables
                .Where(
                    variable => !deadDeclarators
                        .Contains(
                            variable));

        return node
            .WithDeclaration(
                node
                    .Declaration
                    .WithVariables(
                        SeparatedList(
                            survivors)));
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        if (_deadMethodNameSpans
            .Contains(
                node
                    .Identifier
                    .Span)
            && TryStashRelocatableDirectives(
                node))
        {
            return null;
        }

        return base
            .VisitMethodDeclaration(
                node);
    }

    // A region pair contained in the node cancels (no empty husk is left); a region directive
    // whose partner is outside is queued for the next surviving token so the pairing stays
    // balanced. Conditional directives change what compiles, so relocating one is not provably
    // meaning-preserving: a group half inside the node vetoes the removal.
    private bool TryStashRelocatableDirectives(
        SyntaxNode node)
    {
        List<SyntaxTrivia> relocatable
            = [];

        List<int> openRegionIndexes
            = [];

        var openConditionals
            = 0;

        foreach (var trivia in node
            .DescendantTrivia())
        {
            if (!trivia
                .IsDirective)
            {
                continue;
            }

            switch (trivia
                .Kind())
            {
                case SyntaxKind.RegionDirectiveTrivia:
                {
                    openRegionIndexes
                        .Add(
                            relocatable
                                .Count);

                    relocatable
                        .Add(
                            trivia);

                    break;
                }
                case SyntaxKind.EndRegionDirectiveTrivia when openRegionIndexes
                    .Count
                    > 0:
                {
                    // The open region is always the newest relocatable entry (regions nest and
                    // nothing else is appended while one is open), so earlier indexes stay valid.
                    relocatable
                        .RemoveAt(
                            openRegionIndexes[^1]);

                    openRegionIndexes
                        .RemoveAt(
                            openRegionIndexes.Count - 1);

                    break;
                }
                case SyntaxKind.EndRegionDirectiveTrivia:
                {
                    relocatable
                        .Add(
                            trivia);

                    break;
                }
                case SyntaxKind.IfDirectiveTrivia:
                {
                    openConditionals++;

                    break;
                }
                case SyntaxKind.EndIfDirectiveTrivia when openConditionals > 0:
                {
                    openConditionals--;

                    break;
                }
                case SyntaxKind.EndIfDirectiveTrivia:
                case SyntaxKind.ElifDirectiveTrivia when openConditionals == 0:
                case SyntaxKind.ElseDirectiveTrivia when openConditionals == 0:
                {
                    return false;
                }
            }
        }

        if (openConditionals != 0)
        {
            return false;
        }

        _pendingRelocatedDirectives
            .AddRange(
                relocatable);

        return true;
    }

    // Rescued directives each carry their own end-of-line, so prepending them keeps the
    // following token's indentation intact.
    public override SyntaxToken VisitToken(
        SyntaxToken token)
    {
        var visited
            = base
                .VisitToken(
                    token);

        if (_pendingRelocatedDirectives.Count == 0
            || visited
                .IsKind(
                    SyntaxKind.None))
        {
            return visited;
        }

        var relocated
            = visited
                .WithLeadingTrivia(
                    _pendingRelocatedDirectives
                        .Concat(
                            visited
                                .LeadingTrivia));

        _pendingRelocatedDirectives
            .Clear();

        return relocated;
    }
}
