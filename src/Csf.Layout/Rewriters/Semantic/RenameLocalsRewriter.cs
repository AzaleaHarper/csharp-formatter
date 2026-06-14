using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Renames local variables to the camelCase form of their declared type
/// (spec § 4.12 "Rename locals … to camelCase-of-type"). A local
/// <c>var x = new StringBuilder()</c> becomes <c>var stringBuilder = …</c> and
/// every in-scope reference is updated.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARDS. The file-only <see cref="SemanticModel"/> cannot drive
/// <c>SymbolFinder</c> across a solution, so the rename is contained to the
/// declaring method body — sound, because a local's entire scope is its method.
/// A rename is skipped whenever it would not be provably safe:
/// </para>
/// <list type="bullet">
///   <item>the target camelCase name equals the current name (nothing to do);</item>
///   <item>
///     another symbol visible in the method — a parameter, another local, a
///     type-parameter, or another local that would itself rename to the same
///     name — already owns the target name (a collision; the spec says keep the
///     author's role-qualified name);
///   </item>
///   <item>the declared type has no resolvable symbol or is an error type.</item>
/// </list>
/// <para>
/// Only <see cref="LocalDeclarationStatementSyntax"/> declarations are touched.
/// Parameters, fields, <c>foreach</c>/<c>using</c>/pattern variables and
/// non-private fields are out of scope per the spec ("Don't rename public
/// parameters or non-private fields"; parameter renaming is a separate, riskier
/// rewrite not in this task).
/// </para>
/// </remarks>
public sealed class RenameLocalsRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public RenameLocalsRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    /// <summary>
    /// Rewrites every identifier token in the body that binds to a renamed local
    /// — both the declarator and each reference.
    /// </summary>
    private BlockSyntax ApplyRenames(
        BlockSyntax body,
        IReadOnlyDictionary<ILocalSymbol, string> renames)
    {
        // A token can only bind to a renamed local if its TEXT equals that local's
        // current name. Pre-filtering on this cheap string check avoids the costly
        // per-token GetSymbolInfo / GetDeclaredSymbol query for the overwhelming
        // majority of identifiers in a body (which name something else entirely).
        HashSet<string> renameableNames
            = new(
                StringComparer.Ordinal);

        foreach (ILocalSymbol localSymbol in renames.Keys)
        {
            renameableNames
                .Add(
                    localSymbol
                        .Name);
        }

        Dictionary<SyntaxToken, string> tokenToNewName
            = new();

        // Declarators: a nested local function's own declarators belong to its
        // scope, so the walk does not descend into local functions for these.
        foreach (SyntaxNode node in body.DescendantNodes(descendIntoChildren: node => node is not LocalFunctionStatementSyntax))
        {
            if (node is VariableDeclaratorSyntax declarator
                && renameableNames.Contains(declarator.Identifier.ValueText))
            {
                CollectRename(
                    renames,
                    declarator
                        .Identifier,
                    tokenToNewName);
            }
        }

        // References: a reference inside a nested local function CAN bind to an
        // outer local that is being renamed, so this walk descends everywhere.
        foreach (SyntaxNode node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax identifierName
                && renameableNames.Contains(identifierName.Identifier.ValueText))
            {
                CollectRename(
                    renames,
                    identifierName
                        .Identifier,
                    tokenToNewName);
            }
        }

        return body
            .ReplaceTokens(
                tokenToNewName
                    .Keys,
                (original, _) => RenamedToken(tokenToNewName[original], original));
    }

    private void CollectRename(
        IReadOnlyDictionary<ILocalSymbol, string> renames,
        SyntaxToken token,
        Dictionary<SyntaxToken, string> tokenToNewName)
    {
        var iSymbol
            = SymbolForToken(
                token);

        if (iSymbol is ILocalSymbol localSymbol
            && renames.TryGetValue(localSymbol, out string? newName))
        {
            tokenToNewName[token]
                = newName;
        }
    }

    private ISymbol? SymbolForToken(
        SyntaxToken token)
    {
        var syntaxNode
            = token
                .Parent;

        if (syntaxNode is VariableDeclaratorSyntax declarator)
        {
            return _model
                .GetDeclaredSymbol(
                    declarator);
        }

        if (syntaxNode is IdentifierNameSyntax identifierName)
        {
            return _model
                .GetSymbolInfo(
                    identifierName)
                .Symbol;
        }

        return null;
    }

    private static SyntaxToken RenamedToken(
        string newName,
        SyntaxToken original)
        => SyntaxFactory
            .Identifier(
                newName)
            .WithLeadingTrivia(
                original
                    .LeadingTrivia)
            .WithTrailingTrivia(
                original
                    .TrailingTrivia);

    private static bool HasAnyLocalDeclaration(
        BlockSyntax body)
        => body
            .DescendantNodes(descendIntoChildren: node => node is not LocalFunctionStatementSyntax)
            .Any(node => node is LocalDeclarationStatementSyntax);

    /// <summary>
    /// Local declarators declared by a <see cref="LocalDeclarationStatementSyntax"/>
    /// lexically inside the body but not inside a nested local function (a nested
    /// function's locals belong to its own scope and are handled when that
    /// function is visited).
    /// </summary>
    private static IEnumerable<VariableDeclaratorSyntax> LocalDeclarators(
        BlockSyntax body)
        => body
            .DescendantNodes(descendIntoChildren: node => node is not LocalFunctionStatementSyntax)
            .OfType<LocalDeclarationStatementSyntax>()
            .SelectMany(
                local =>
                    local
                        .Declaration
                        .Variables);

    /// <summary>
    /// Every identifier that is in scope across the method body and is <em>not</em>
    /// a renameable local declaration — parameters, type parameters, the containing
    /// type's own type parameters, AND every other local-declaring construct the
    /// rewriter does NOT consider renameable (deconstruction declarations
    /// <c>(var x, var y) = …</c>, <c>out var x</c>, <c>foreach (var x in …)</c>,
    /// pattern <c>obj is Foo x</c>, <c>catch (… x)</c>). A rename target must not
    /// collide with any of these.
    /// </summary>
    private static HashSet<string> NamesAlreadyInScope(
        BlockSyntax body)
    {
        HashSet<string> names
            = new(
                StringComparer.Ordinal);

        var syntaxNode
            = body
                .Parent!;

        foreach (ParameterSyntax parameter in syntaxNode.DescendantNodes().OfType<ParameterSyntax>().Where(parameter => parameter.Identifier.ValueText.Length > 0))
        {
            names
                .Add(
                    parameter
                        .Identifier
                        .ValueText);
        }

        foreach (TypeParameterSyntax typeParameter in syntaxNode.AncestorsAndSelf().SelectMany(ancestor => ancestor.ChildNodes().OfType<TypeParameterListSyntax>()).SelectMany(list => list.Parameters))
        {
            names
                .Add(
                    typeParameter
                        .Identifier
                        .ValueText);
        }

        foreach (string name in NonLocalDeclarationStatementBindings(body))
        {
            names
                .Add(
                    name);
        }

        return names;
    }

    // The identifier text of every local binding inside `body` that is NOT a
    // `LocalDeclarationStatementSyntax` variable. These can't be renamed by this
    // rewriter (it only walks `LocalDeclarators`), so they must register as
    // reserved names — otherwise it can rename a renameable local to a name
    // already taken by, say, a deconstruction var in the same scope and produce
    // CS0128.
    private static IEnumerable<string> NonLocalDeclarationStatementBindings(
        BlockSyntax body)
    {
        foreach (SyntaxNode node in body.DescendantNodes(descendIntoChildren: n => n is not LocalFunctionStatementSyntax))
        {
            switch (node)
            {
                case VariableDeclaratorSyntax forUsingFixedDeclarator when forUsingFixedDeclarator.Parent is VariableDeclarationSyntax variableDeclaration && variableDeclaration.Parent is not LocalDeclarationStatementSyntax:
                {
                    // A for / using / fixed statement declares its variable in a
                    // VariableDeclarationSyntax not wrapped in a
                    // LocalDeclarationStatementSyntax, so LocalDeclarators never
                    // sees it and it is not renameable — but it IS in scope, so a
                    // rename target must not collide with it (#245: `Entry next`
                    // renamed to `entry` over a `for (Entry entry …)` → CS0136).
                    yield return forUsingFixedDeclarator.Identifier.ValueText;

                    break;
                }
                case SingleVariableDesignationSyntax single when single.Parent is not VariableDeclaratorSyntax:
                {
                    yield return single.Identifier.ValueText;

                    break;
                }
                case ForEachStatementSyntax forEach when forEach.Identifier.ValueText.Length > 0:
                {
                    yield return forEach.Identifier.ValueText;

                    break;
                }
                case CatchDeclarationSyntax catchDeclaration when catchDeclaration.Identifier.ValueText.Length > 0:
                {
                    yield return catchDeclaration.Identifier.ValueText;

                    break;
                }
            }
        }
    }

    /// <summary>
    /// The set of local names that are still occupied — every declared local
    /// name minus the current names of the applied renames (those are vacated) —
    /// excluding <paramref name="self"/>, whose own name is the target candidate's
    /// to reclaim.
    /// </summary>
    private static HashSet<string> OccupiedNamesExcept(
        HashSet<ILocalSymbol> applied,
        IReadOnlyList<(ILocalSymbol Symbol, string Target)> candidates,
        HashSet<string> existingLocalNames,
        ILocalSymbol self)
    {
        HashSet<string> occupied
            = new(
                existingLocalNames,
                StringComparer.Ordinal);

        foreach ((ILocalSymbol Symbol, string Target) candidate in candidates)
        {
            if (applied.Contains(candidate.Symbol))
            {
                occupied
                    .Remove(
                        candidate
                            .Symbol
                            .Name);
            }
        }

        occupied
            .Remove(
                self
                    .Name);

        return occupied;
    }

    /// <summary>
    /// Decides which locals declared directly within <paramref name="body"/> can
    /// be safely renamed, returning a symbol → new-name map.
    /// </summary>
    /// <remarks>
    /// Two passes. First, each local's camelCase-of-type target name is computed
    /// (locals whose type yields no target, or whose target equals the current
    /// name, are not candidates). Second, the set of renames that will actually
    /// be APPLIED is settled (see <see cref="SettleAppliedRenames"/>): a candidate
    /// is applied only when its target is unambiguously free given the OTHER
    /// applied renames. A name is "vacated" — and so available as another
    /// candidate's target — only if the candidate currently holding it is itself
    /// an applied rename; a candidate whose rename is rejected KEEPS its name and
    /// continues to block that target.
    /// </remarks>
    private Dictionary<ILocalSymbol, string> PlanRenames(
        BlockSyntax body)
    {
        var reservedNames
            = NamesAlreadyInScope(
                body);

        var disabledTextGuard
            = DisabledTextGuard.ForNode(
                body);

        List<(ILocalSymbol Symbol, string Target)> candidates
            = new();

        HashSet<string> existingLocalNames
            = new(
                StringComparer.Ordinal);

        Dictionary<string, int> targetWantCount
            = new(
                StringComparer.Ordinal);

        foreach (VariableDeclaratorSyntax declarator in LocalDeclarators(body))
        {
            if (_model
                    .GetDeclaredSymbol(
                        declarator) is not ILocalSymbol localSymbol)
            {
                continue;
            }

            existingLocalNames
                .Add(
                    localSymbol
                        .Name);

            var target
                = TargetNameFor(
                    localSymbol);

            if (target is null
                || target == localSymbol.Name)
            {
                continue;
            }

            if (disabledTextGuard.MightReference(localSymbol.Name))
            {
                // A reference may be hidden in an inactive #if branch (see DisabledTextGuard).
                continue;
            }

            candidates
                .Add(
                    (
                        localSymbol,
                        target));

            targetWantCount[target]
                = targetWantCount.GetValueOrDefault(target) + 1;
        }

        return SettleAppliedRenames(
            candidates,
            existingLocalNames,
            reservedNames,
            targetWantCount);
    }

    /// <summary>
    /// The camelCase-of-type name for a local, or <see langword="null"/> when the
    /// type has no <em>sensible</em> identifier form to rename to.
    /// </summary>
    /// <remarks>
    /// The rename targets only a <em>non-generic named class / struct / record /
    /// interface / enum / delegate</em> — the case the global naming rule is
    /// written for (<c>StringBuilder stringBuilder</c>). It deliberately skips:
    /// <list type="bullet">
    ///   <item>
    ///     built-in primitives (<see cref="SpecialType"/> set) — the .NET
    ///     convention never names an <c>int</c> local <c>int32</c>; the author's
    ///     name (<c>attempts</c>, <c>count</c>) is the meaningful one;
    ///   </item>
    ///   <item>
    ///     generic types — camelCasing a constructed type drops its type
    ///     arguments, so <c>List&lt;int&gt;</c> would flatten to a bland
    ///     <c>list</c> and <c>Func&lt;…&gt;</c> to <c>func</c>; the author's
    ///     role name is kept;
    ///   </item>
    ///   <item>
    ///     anonymous / tuple / array / pointer / type-parameter types — none has
    ///     a plain named-type spelling.
    ///   </item>
    /// </list>
    /// </remarks>
    private static string? TargetNameFor(
        ILocalSymbol localSymbol)
    {
        var iTypeSymbol
            = localSymbol
                .Type;

        if (iTypeSymbol.TypeKind == TypeKind.Error)
        {
            return null;
        }

        if (iTypeSymbol.IsAnonymousType
            || iTypeSymbol.IsTupleType)
        {
            return null;
        }

        if (iTypeSymbol is IArrayTypeSymbol
            or IPointerTypeSymbol
            or ITypeParameterSymbol)
        {
            return null;
        }

        // A built-in primitive — its type-derived name (`int32`, `boolean`) is
        // never a good variable name; keep the author's name.
        if (iTypeSymbol.SpecialType != SpecialType.None)
        {
            return null;
        }

        // A constructed generic — camelCasing the bare name loses the type
        // arguments and produces a bland name; keep the author's name.
        if (iTypeSymbol is INamedTypeSymbol
            {
                IsGenericType: true
            })
        {
            return null;
        }

        var typeName
            = iTypeSymbol
                .Name;

        if (string.IsNullOrEmpty(typeName)
            || !char.IsLetter(typeName[0]))
        {
            return null;
        }

        return IdentifierNaming.ToCamelCase(
            typeName);
    }

    /// <summary>
    /// Resolves the set of renames that will actually be APPLIED, returning a
    /// symbol → new-name map containing exactly those.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A candidate is applied only when its target name is held by nobody that
    /// is not itself an applied rename. Because applied-ness is therefore
    /// mutually dependent — if candidate A's rename is rejected, a candidate B
    /// that targets A's current name must also be rejected — the set is settled
    /// by a clearly-terminating fixed point: start by optimistically assuming
    /// every candidate applies, then repeatedly drop any candidate whose target
    /// is blocked given the names still occupied by the surviving set. Each pass
    /// only ever removes candidates, so it terminates in at most
    /// <c>candidates.Count</c> passes.
    /// </para>
    /// <para>
    /// A target is blocked when a parameter / type-parameter reserves it, when
    /// two candidates compete for it (the spec's same-type-collision guard — both
    /// keep their role names), or when a local still occupies it. A local still
    /// occupies its current name unless that local is itself an applied rename
    /// (then the name is vacated). This keeps the pass idempotent — a settled set
    /// of names yields no candidates and so no further renames — while
    /// guaranteeing no two locals / parameters in a scope end up sharing a name.
    /// </para>
    /// </remarks>
    private static Dictionary<ILocalSymbol, string> SettleAppliedRenames(
        IReadOnlyList<(ILocalSymbol Symbol, string Target)> candidates,
        HashSet<string> existingLocalNames,
        HashSet<string> reservedNames,
        Dictionary<string, int> targetWantCount)
    {
        HashSet<ILocalSymbol> applied
            = new(
                candidates
                    .Select(candidate => candidate.Symbol),
                SymbolEqualityComparer.Default);

        bool removedAny;

        bool TargetIsBlocked(
            (ILocalSymbol Symbol, string Target) candidate)
        {
            if (reservedNames.Contains(candidate.Target))
            {
                return true;
            }

            if (targetWantCount[candidate.Target] > 1)
            {
                return true;
            }

            // A local still occupies its current name unless it is itself an
            // applied rename (vacated). The candidate's own name is its own to
            // give up, so it never blocks itself.
            return OccupiedNamesExcept(
                applied,
                candidates,
                existingLocalNames,
                candidate
                    .Symbol)
                .Contains(
                    candidate
                        .Target);
        }

        do
        {
            removedAny
                = false;

            foreach ((ILocalSymbol Symbol, string Target) candidate in candidates)
            {
                if (applied.Contains(candidate.Symbol)
                    && TargetIsBlocked(candidate))
                {
                    applied
                        .Remove(
                            candidate
                                .Symbol);

                    removedAny
                        = true;
                }
            }
        }
        while (removedAny);

        Dictionary<ILocalSymbol, string> renames
            = new(
                SymbolEqualityComparer.Default);

        foreach ((ILocalSymbol symbol, string target) in candidates)
        {
            if (applied.Contains(symbol))
            {
                renames
                    .Add(
                        symbol,
                        target);
            }
        }

        return renames;
    }

    private SyntaxNode RewriteBodyOwner(
        BlockSyntax? body,
        SyntaxNode owner)
    {
        // An expression-bodied member has no local declarations to rename.
        if (body is null)
        {
            return owner;
        }

        // Cheap syntactic pre-check: skip the semantic pass entirely for a body
        // with no local declarations (the common case).
        if (!HasAnyLocalDeclaration(
            body))
        {
            return owner;
        }

        var renames
            = PlanRenames(
                body);

        if (renames.Count == 0)
        {
            return owner;
        }

        var blockSyntax
            = ApplyRenames(
                body,
                renames);

        return owner
            .ReplaceNode(
                body,
                blockSyntax);
    }

    public override SyntaxNode? VisitAccessorDeclaration(
        AccessorDeclarationSyntax node)
        => RewriteBodyOwner(node.Body, node);

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
        => RewriteBodyOwner(node.Body, node);

    public override SyntaxNode? VisitConversionOperatorDeclaration(
        ConversionOperatorDeclarationSyntax node)
        => RewriteBodyOwner(node.Body, node);

    public override SyntaxNode? VisitLocalFunctionStatement(
        LocalFunctionStatementSyntax node)
        => RewriteBodyOwner(node.Body, node);

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
        => RewriteBodyOwner(node.Body, node);

    public override SyntaxNode? VisitOperatorDeclaration(
        OperatorDeclarationSyntax node)
        => RewriteBodyOwner(node.Body, node);
}
