using Microsoft.CodeAnalysis;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Puts a rewritten root back into a tree with the parse options and the path of the tree it was
/// rewritten from.
/// </summary>
/// <remarks>
/// Roslyn gives the root a rewriter returns a tree of its own, as if parsed with the default
/// options: the newest language version, no preprocessor symbols and no file path. Bound in a
/// project's compilation, such a tree binds at the newest C#, whatever the project's language
/// version: from C# 14 a call on an array can take a span overload where C# 13 takes an
/// <c>IEnumerable</c> one, so a member the project's build calls looks unused. And the workspace
/// cannot find the tree's file by its path. The semantic pipeline's rebind after each rule,
/// unused_private_member's after each removal, and the file's TODO-tagged tree come through here.
/// </remarks>
public static class TreeOrigin
{
    /// <summary>
    /// <paramref name="root"/>, in a tree with <paramref name="origin"/>'s parse options, path and
    /// encoding: the same root when its tree already has them, else the root of a new tree. The new
    /// tree's root is a copy, so a caller goes on with the returned root, not the one it passed.
    /// </summary>
    public static TRoot Restore<TRoot>(
        SyntaxTree origin,
        TRoot root)
        where TRoot : SyntaxNode
    {
        var syntaxTree
            = root
                .SyntaxTree;

        if (syntaxTree == origin
            || syntaxTree.FilePath == origin.FilePath
                && syntaxTree
                    .Options
                    .Equals(
                        origin
                            .Options))
        {
            return root;
        }

        return (TRoot)origin
            .WithRootAndOptions(
                root,
                origin
                    .Options)
            .GetRoot();
    }
}
