using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Computes, once per project compilation, the files that hold at least one
/// <see cref="UnusedPrivateMemberRewriter"/> removal candidate: a <c>CS0169</c>/<c>CS0414</c>
/// field or a private method <see cref="CompilationUsageIndex"/> proves unreachable.
/// </summary>
/// <remarks>
/// <para>
/// Deciding one file needs the whole project bound (the compilation's diagnostics plus a
/// reachability walk over every tree), and each per-file invocation rebinds a fresh compilation,
/// so the memo never shares across files and the cost is O(files²). Computing the candidate set
/// once over the stable project compilation lets the per-file rule skip its whole-compilation
/// work for every file outside the set, the common case.
/// </para>
/// <para>
/// The set is a superset of what the rule removes: the per-member safety floor only ever shrinks
/// the removals, so a file holding any raw signal stays in the set, and a skip can only cost a
/// missed cleanup, never a wrong removal. The project compilation's parse options can resolve an
/// <c>#if</c>-gated reference the per-file tree does not, which only ever drops a file from the
/// set, the safe direction.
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
        => diagnostic
            .Id is "CS0169"
                or "CS0414";

    // Must mirror the rule's own method path exactly (reachability and shape), or a file it
    // would change could be skipped.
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
            if (filesWithDeadCandidates
                .Contains(
                    syntaxTree
                        .FilePath))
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
                        syntaxTree
                            .FilePath);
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
                method => IsDeadRemovableMethod(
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

        if (compilationUsageIndex
            .IsLive(
                methodSymbol))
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
