using System.Diagnostics.CodeAnalysis;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Proves from the loaded workspace that a member's initializers run no code
/// (<see cref="InitializerProof"/>), for the whole-set member reorder. The proof comes from
/// the project's own compilations, which hold every file of the project and its
/// references, so it does not depend on which files a run was given: a hook that formats
/// the staged files decides as a check over the whole repository does.
/// </summary>
public sealed class InitializerProofs(
    WorkspaceModel workspaceModel)
{
    /// <summary>
    /// The proof for one file, or <see langword="null"/> when the file lacks a compilation
    /// for a framework it is built for (<see cref="WorkspaceModel.EveryCompilationOf"/>),
    /// or a compilation holds a text other than <paramref name="source"/>, the text being
    /// reordered.
    /// </summary>
    internal FileInitializerProof? For(
        string path,
        string source)
    {
        if (workspaceModel
                .EveryCompilationOf(
                    path) is not { } projectCompilations)
        {
            return null;
        }

        List<(Compilation Compilation, SyntaxTree Tree)> bindings
            = [];

        foreach (var projectCompilation in projectCompilations)
        {
            if (projectCompilation
                    .SyntaxTreeFor(
                        path) is not { } syntaxTree)
            {
                return null;
            }

            if (!string
                .Equals(
                    syntaxTree
                        .GetText()
                        .ToString(),
                    source,
                    StringComparison.Ordinal))
            {
                return null;
            }

            bindings
                .Add(
                    (
                        projectCompilation
                            .Compilation,
                        syntaxTree));
        }

        return bindings.Count == 0
            ? null
            : new FileInitializerProof(
                bindings);
    }
}

/// <summary>
/// Proves a member of one file runs no code in every (project, target framework)
/// compilation that holds the file: a type can differ between frameworks.
/// </summary>
internal sealed class FileInitializerProof(
    IReadOnlyList<(Compilation Compilation, SyntaxTree Tree)> bindings)
{
    internal bool RunsNoCode(
        MemberDeclarationSyntax member)
        => bindings
            .All(
                binding => BindsTheSameMember(
                    binding,
                    out var bound,
                    member)
                    && InitializerProof
                        .RunsNoCode(
                            binding
                                .Compilation
                                .GetSemanticModel(
                                    binding
                                        .Tree),
                            bound));

    // `member` is from a tree parsed from the same text, so the member the compilation
    // holds has the same span and kind; one parsed differently (a region `#if` leaves out
    // in the project) proves nothing.
    private static bool BindsTheSameMember(
        (Compilation Compilation, SyntaxTree Tree) binding,
        [NotNullWhen(true)] out MemberDeclarationSyntax? bound,
        MemberDeclarationSyntax member)
    {
        bound
            = binding
                .Tree
                .GetRoot()
                .FindNode(
                    member
                        .Span) as MemberDeclarationSyntax;

        return bound is not null
            && bound.RawKind == member.RawKind
            && bound.Span == member.Span;
    }
}
