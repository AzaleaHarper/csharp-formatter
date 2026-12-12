using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The set of file paths in a project compilation that hold at least one
/// <see cref="UnusedPrivateMemberRewriter"/> REMOVAL CANDIDATE — a field the compiler flags
/// <c>CS0169</c>/<c>CS0414</c>, or a <c>private</c> method the whole-compilation reachability
/// (<see cref="CompilationUsageIndex"/>) proves unreachable. The two whole-compilation signals are
/// paid EXACTLY ONCE here (per project compilation), not once per file.
/// </summary>
/// <remarks>
/// <para>
/// WHY. The rule is csf's only <see cref="RuleScope.CrossFile"/> rule: to decide one file it binds
/// the WHOLE project (<c>Compilation.GetDiagnostics()</c> for the fields + the reachability walk
/// over every tree for the methods). Each per-file invocation rebinds a fresh compilation
/// (<c>ReplaceSyntaxTree</c>), so the <see cref="CompilationUsageIndex"/> memo never shares across
/// files and the cost is O(files × files). This analysis computes the candidate file set ONCE over
/// the STABLE project compilation; the per-file rule then SHORT-CIRCUITS — skipping its own
/// whole-compilation work — for any file NOT in the set (the common case: a file with nothing dead).
/// O(files × files) becomes O(files).
/// </para>
/// <para>
/// SUPERSET, SO SAFE. The per-member safety floor (attribute / disabled-<c>#if</c> / side-effect /
/// soundness gates) only ever SHRINKS what the rule removes, so a file that holds any raw signal is
/// kept in the set even if the floor would spare every candidate. A file the rule would touch is
/// therefore never excluded: every real removal still runs, byte-identical, through the unchanged
/// per-file path. A skip only ever costs a missed cleanup (kept member), never a wrong removal.
/// Computed over the project compilation's parse options, which can resolve an <c>#if</c>-gated
/// reference the per-file render tree does not — a difference that only ever KEEPS more (drops a
/// file from the set), the safe direction.
/// </para>
/// </remarks>
public static class ProjectDeadCandidateAnalysis
{
    /// <summary>
    /// The file paths in <paramref name="compilation"/> that hold a removal candidate. Empty when
    /// the project has none — the whole project then short-circuits the rule.
    /// </summary>
    public static IReadOnlySet<string> FilesWithDeadCandidates(
        Compilation compilation)
    {
        ArgumentNullException
            .ThrowIfNull(
                compilation);

        HashSet<string> filesWithDeadCandidates
            = new(
                StringComparer.Ordinal);

        CollectUnusedFieldFiles(
            compilation,
            filesWithDeadCandidates);

        CollectDeadMethodFiles(
            compilation,
            filesWithDeadCandidates);

        return filesWithDeadCandidates;
    }

    // Files holding a CS0169 ("field never used") or CS0414 ("assigned but never read") declarator —
    // the compiler's own whole-compilation field diagnostics, computed once.
    private static void CollectUnusedFieldFiles(
        Compilation compilation,
        HashSet<string> filesWithDeadCandidates)
    {
        foreach (var diagnostic in compilation
                .GetDiagnostics())
        {
            if (!IsUnusedFieldDiagnostic(
                diagnostic))
            {
                continue;
            }

            if (diagnostic
                    .Location
                    .SourceTree is not
                {
                    FilePath:
                    {
                        Length: > 0
                    } filePath
                })
            {
                continue;
            }

            filesWithDeadCandidates
                .Add(
                    filePath);
        }
    }

    private static bool IsUnusedFieldDiagnostic(
        Diagnostic diagnostic)
        => diagnostic.Id is "CS0169" or "CS0414";

    // Files holding a private method the reachability index proves unreachable AND removable in
    // shape — the same two signals the rule's method path uses, over the same once-built index.
    private static void CollectDeadMethodFiles(
        Compilation compilation,
        HashSet<string> filesWithDeadCandidates)
    {
        var compilationUsageIndex
            = CompilationUsageIndex
                .ForCompilation(
                    compilation);

        foreach (var syntaxTree in compilation
                .SyntaxTrees)
        {
            if (filesWithDeadCandidates.Contains(syntaxTree.FilePath))
            {
                continue;
            }

            if (TreeHasDeadRemovableMethod(
                compilation,
                compilationUsageIndex,
                syntaxTree))
            {
                filesWithDeadCandidates
                    .Add(
                        syntaxTree.FilePath);
            }
        }
    }

    private static bool TreeHasDeadRemovableMethod(
        Compilation compilation,
        CompilationUsageIndex compilationUsageIndex,
        SyntaxTree syntaxTree)
    {
        var semanticModel
            = compilation
                .GetSemanticModel(
                    syntaxTree);

        return syntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Any(
                method =>
                    IsDeadRemovableMethod(
                        compilationUsageIndex,
                        method,
                        semanticModel));
    }

    private static bool IsDeadRemovableMethod(
        CompilationUsageIndex compilationUsageIndex,
        MethodDeclarationSyntax method,
        SemanticModel semanticModel)
    {
        if (semanticModel
                .GetDeclaredSymbol(
                    method) is not { } methodSymbol)
        {
            return false;
        }

        if (compilationUsageIndex.IsLive(methodSymbol))
        {
            return false;
        }

        if (!UnusedMemberSafety
            .IsRemovableShape(
                methodSymbol,
                semanticModel))
        {
            return false;
        }

        return !UnusedMemberSafety
            .IsProtectedByAttribute(
                methodSymbol);
    }
}
