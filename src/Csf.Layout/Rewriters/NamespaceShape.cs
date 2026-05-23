using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Shared predicates describing the namespace shape that <see
/// cref="FileScopedNamespaceRewriter"/> converts to file-scoped form. Both that
/// rewriter and <see cref="NamespaceUsingsPreserveRewriter"/> must agree on this
/// shape: hoisting body-level usings is only safe for the exact same files that
/// become file-scoped, otherwise a using's resolution scope can silently change.
/// </summary>
internal static class NamespaceShape
{
    /// <summary>
    /// True when <paramref name="compilationUnit"/> contains exactly one
    /// top-level member, that member is a block-scoped namespace, and the
    /// namespace does not itself nest another namespace. A nested namespace
    /// would become a block namespace sharing the file with the rewritten
    /// file-scoped one — that combination is a compile error.
    /// </summary>
    public static bool IsSoleTopLevelNamespace(
        CompilationUnitSyntax compilationUnit,
        out NamespaceDeclarationSyntax? sole)
    {
        sole
            = null;

        if (compilationUnit.Members.Count != 1)
        {
            return false;
        }

        if (compilationUnit
                .Members[0] is not NamespaceDeclarationSyntax namespaceDecl)
        {
            return false;
        }

        if (NestsAnotherNamespace(namespaceDecl))
        {
            return false;
        }

        sole
            = namespaceDecl;

        return true;
    }

    /// <summary>
    /// True when <paramref name="namespaceDecl"/> contains another namespace
    /// declaration anywhere in its body.
    /// </summary>
    public static bool NestsAnotherNamespace(
        NamespaceDeclarationSyntax namespaceDecl)
        => namespaceDecl
            .DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Any();
}
