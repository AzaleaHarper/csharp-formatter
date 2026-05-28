using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Enforces the <c>Async</c> suffix on non-public methods that return
/// <see cref="System.Threading.Tasks.Task"/> /
/// <see cref="System.Threading.Tasks.ValueTask"/> /
/// <see cref="System.Collections.Generic.IAsyncEnumerable{T}"/> (spec § 4.12).
/// The declaration and every in-file call site are renamed. Public methods are
/// <em>not</em> rewritten — renaming a public method is an API break — they are
/// recorded on <see cref="MemberRenameRewriter.Warnings"/> instead.
/// </summary>
/// <remarks>
/// CORRECTNESS GUARDS. A method is renamed only when the rename is provably safe within
/// this file: it is non-public; its name does not already end in <c>Async</c>; no other
/// method of the same name already carries the <c>Async</c> suffix in the same type (a
/// collision); and <see cref="MemberRenameRewriter.RenameWouldDesynchronize"/> clears it
/// (not an override / interface implementation / partial-type member). The semantic model
/// confirms the return type really is awaitable.
/// </remarks>
public sealed class AsyncSuffixRewriter
    : MemberRenameRewriter
{
    private const string AsyncSuffix
        = "Async";

    public AsyncSuffixRewriter(
        SemanticModel model)
        : base(
            model) { }

    protected override void PlanRenames(
        CompilationUnitSyntax compilationUnit)
    {
        foreach (MethodDeclarationSyntax method in compilationUnit.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            ConsiderMethod(
                method);
        }
    }

    private void ConsiderMethod(
        MethodDeclarationSyntax method)
    {
        if (Model
                .GetDeclaredSymbol(
                    method) is not IMethodSymbol symbol)
        {
            return;
        }

        if (IsProgramEntryPoint(symbol))
        {
            return;
        }

        if (!ReturnsAwaitable(
            symbol))
        {
            return;
        }

        if (symbol.Name.EndsWith(AsyncSuffix, StringComparison.Ordinal))
        {
            return;
        }

        if (IsExternallyReferenceable(symbol))
        {
            Warn(
                $"{symbol
                    .DeclaredAccessibility
                    .ToString()
                    .ToLowerInvariant()} Task-returning method '{symbol
                    .Name}' should be suffixed 'Async' (not auto-rewritten — would break callers)");

            return;
        }

        if (!IsSafeToRename(
            symbol))
        {
            return;
        }

        if (MightAppearInDisabledText(symbol.Name))
        {
            // A call site may be hidden in an inactive #if branch (see DisabledTextGuard).
            return;
        }

        Renames
            .Add(
                symbol,
                $"{symbol
                    .Name}{AsyncSuffix}");
    }

    // The C# program entry point is, semantically, Compilation.GetEntryPoint(default) — Roslyn's
    // resolved entry-point method. We compare against that first. The syntactic `static Main`
    // fallback covers compilations where OutputKind isn't Console/WindowsApplication (csf's
    // per-project compilation uses the loader's default OutputKind, so GetEntryPoint can return
    // null; the fallback keeps the guard correct regardless). Either match ⇒ skip rename.
    // Top-level statements compile to a synthetic entry point with no source method declaration
    // and so are unaffected by either branch.
    private bool IsProgramEntryPoint(
        IMethodSymbol symbol)
        => SymbolEqualityComparer
            .Default
            .Equals(
                symbol,
                Model
                    .Compilation
                    .GetEntryPoint(
                        default))
            || symbol.IsStatic && symbol.Name == "Main";

    private static bool ReturnsAwaitable(
        IMethodSymbol symbol)
    {
        var iTypeSymbol
            = symbol
                .ReturnType;

        if (iTypeSymbol.TypeKind == TypeKind.Error)
        {
            return false;
        }

        // Compare the type's metadata name + namespace directly rather than allocating a
        // fully-qualified display string per method.
        return IsAwaitableType(
            iTypeSymbol
                .OriginalDefinition);
    }

    private static bool IsAwaitableType(
        ITypeSymbol type)
        => type switch
        {

            {
                MetadataName: "Task"
                or "Task`1"
                or "ValueTask"
                or "ValueTask`1"
            } => IsNamespace(
                "System.Threading.Tasks",
                type),

            {
                MetadataName: "IAsyncEnumerable`1"
            } => IsNamespace(
                "System.Collections.Generic",
                type),
            _ => false,
        };

    private static bool IsNamespace(
        string expected,
        ITypeSymbol type)
    {
        var iNamespaceSymbol
            = type
                .ContainingNamespace;

        return iNamespaceSymbol is not null
            && !iNamespaceSymbol
                .IsGlobalNamespace
            && iNamespaceSymbol.ToDisplayString() == expected;
    }

    private static bool IsSafeToRename(
        IMethodSymbol symbol)
        => !RenameWouldDesynchronize(symbol) && !NameIsTaken(symbol);

    private static bool NameIsTaken(
        IMethodSymbol symbol)
    {
        var targetName
            = $"{symbol
                .Name}{AsyncSuffix}";

        return symbol.ContainingType.GetMembers(targetName).Length > 0;
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        var methodDeclarationSyntax
            = (MethodDeclarationSyntax)base
                .VisitMethodDeclaration(
                    node)!;

        return methodDeclarationSyntax
            .WithIdentifier(
                RenamedDeclaration(
                    Model
                        .GetDeclaredSymbol(
                            node),
                    methodDeclarationSyntax
                        .Identifier));
    }
}
