using System;
using System.Collections.Generic;
using System.Linq;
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

        _model = model;
    }

    /// <summary>
    /// Rewrites every identifier token in the body that binds to a renamed local
    /// — both the declarator and each reference.
    /// </summary>
    private BlockSyntax ApplyRenames(
        BlockSyntax body,
        IReadOnlyDictionary<ILocalSymbol, string> renames)
    {
        var declaratorTokens
            = body
                .DescendantNodes(descendIntoChildren: node => node is not LocalFunctionStatementSyntax)
                .OfType<VariableDeclaratorSyntax>()
                .Select(
                    declarator =>
                    declarator
                        .Identifier);

        var referenceTokens
            = body
                .DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Select(
                    identifier =>
                    identifier
                        .Identifier);

        var tokenToNewName = new Dictionary<SyntaxToken, string>();

        foreach (SyntaxToken token in declaratorTokens.Concat(referenceTokens))
        {
            CollectRename(
                renames,
                token,
                tokenToNewName);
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
        var iSymbol = SymbolForToken(
            token);

        if (iSymbol is ILocalSymbol localSymbol
            && renames.TryGetValue(localSymbol, out string? newName))
        {
            tokenToNewName[token] = newName;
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
    /// a renameable local declaration — parameters, type parameters, and the
    /// containing type's own type parameters. A rename must not collide with these.
    /// </summary>
    private static HashSet<string> NamesAlreadyInScope(
        BlockSyntax body)
    {
        var names = new HashSet<string>(
            StringComparer.Ordinal);

        var syntaxNode = body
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

        return names;
    }

    /// <summary>
    /// Decides which locals declared directly within <paramref name="body"/> can
    /// be safely renamed, returning a symbol → new-name map.
    /// </summary>
    /// <remarks>
    /// Two passes. First, each local's camelCase-of-type target name is computed
    /// (locals whose type yields no target, or whose target equals the current
    /// name, are not candidates). Second, a candidate is renamed only when its
    /// target is unambiguously free: no parameter / type-parameter holds it
    /// (<paramref name="body"/>'s reserved names), no other local — renamed or
    /// not — already carries it, and no <em>other</em> candidate wants the same
    /// target. The last clause is the spec's "same-type collision" guard: when
    /// two same-type locals would both rename to the same name, <em>both</em>
    /// keep the author's role-qualified names.
    /// </remarks>
    private Dictionary<ILocalSymbol, string> PlanRenames(
        BlockSyntax body)
    {
        var reservedNames = NamesAlreadyInScope(
            body);

        var candidates = new List<(ILocalSymbol Symbol, string Target)>();

        var existingLocalNames = new HashSet<string>(
            StringComparer.Ordinal);

        var targetWantCount = new Dictionary<string, int>(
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

            var target = TargetNameFor(
                localSymbol);

            if (target is null
                || target == localSymbol.Name)
            {
                continue;
            }

            candidates
                .Add(
                    (
                    localSymbol,
                    target));

            targetWantCount[target] = targetWantCount.GetValueOrDefault(target) + 1;
        }

        // IDEMPOTENCY GUARD: a target name held by a local that is ITSELF a rename
        // candidate is not a real collision — that name is vacated once the renames
        // apply. Checking against the raw `existingLocalNames` would skip a rewrite
        // (`normalized` → `doc` blocked because `doc` is taken) that a SECOND format
        // pass — run after `doc` has been renamed away — would then perform, breaking
        // format(format(x)) == format(x). Only a local that STAYS put can block a
        // target, so the collision set excludes every candidate's current name.
        var stayingLocalNames = new HashSet<string>(
            existingLocalNames,
            StringComparer.Ordinal);

        stayingLocalNames
            .ExceptWith(
                candidates
                .Select(
                    candidate =>
                    candidate
                        .Symbol
                        .Name));

        var renames = new Dictionary<ILocalSymbol, string>(
            SymbolEqualityComparer.Default);

        foreach ((ILocalSymbol symbol, string target) in candidates)
        {
            if (TargetIsFree(reservedNames, stayingLocalNames, target, targetWantCount))
            {
                renames
                    .Add(
                        symbol,
                        target);
            }
        }

        return renames;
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

    private static bool TargetIsFree(
        HashSet<string> reservedNames,
        HashSet<string> stayingLocalNames,
        string target,
        Dictionary<string, int> targetWantCount)
    {
        if (reservedNames.Contains(target))
        {
            return false;
        }

        // A local that STAYS PUT (not itself a rename candidate) already carries
        // this name — a genuine collision. A candidate's current name is excluded
        // from this set because that name is vacated when the renames apply.
        if (stayingLocalNames.Contains(target))
        {
            return false;
        }

        // Two candidates competing for the same target: skip both.
        return targetWantCount[target] == 1;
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

        var renames = PlanRenames(
            body);

        if (renames.Count == 0)
        {
            return owner;
        }

        var blockSyntax = ApplyRenames(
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
