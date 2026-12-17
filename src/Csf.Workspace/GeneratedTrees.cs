using Csf.Layout;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Tells the parameter reorder which of its syntax trees come from generated files
/// (spec § 15, <see cref="GeneratedCode"/>). csf never formats those, so the reorder
/// must change nothing they declare or reach: a signature changed without them would
/// leave their calls bound to the wrong parameters, and their own calls to a reordered
/// method would never be rewritten.
/// </summary>
internal static class GeneratedTrees
{
    /// <summary>
    /// A test for "this tree's file is generated", reading the <c>generated_code</c> key
    /// from the <c>.editorconfig</c> files that govern the trees' paths. When none sets
    /// the key, only the file's name and header decide. Nothing is read until the first
    /// tree is asked about, so a run with no reorder candidate pays nothing. Safe to call
    /// concurrently.
    /// </summary>
    public static Func<SyntaxTree, bool> Test(
        IEnumerable<SyntaxTree> trees)
    {
        Lazy<Func<SyntaxTree, bool>> test
            = new(
                () => Resolve(
                    trees));

        return tree => test
            .Value(
                tree);
    }

    private static Func<SyntaxTree, bool> Resolve(
        IEnumerable<SyntaxTree> trees)
    {
        var paths
            = trees
                .Select(
                    tree => tree
                        .FilePath)
                .Where(
                    Path.IsPathRooted)
                .Distinct(
                    StringComparer.Ordinal)
                .ToList();

        var resolver
            = CsfConfigResolver
                .ForScope(
                    paths);

        if (!resolver
            .AnyConfigSets(
                GeneratedCode.EditorConfigKey))
        {
            return tree => GeneratedCode
                .IsGenerated(
                    editorConfig: null,
                    tree: tree);
        }

        return tree => GeneratedCode
            .IsGenerated(
                Path
                    .IsPathRooted(
                        tree
                            .FilePath)
                    ? resolver
                        .For(
                            tree
                                .FilePath)
                        .RawKeys
                    : null,
                tree);
    }
}
