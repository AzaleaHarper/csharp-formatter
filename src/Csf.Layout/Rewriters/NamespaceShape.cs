using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// The namespace shape <see cref="FileScopedNamespaceRewriter"/> converts: a sole top-level
/// block namespace that nests no other namespace.
/// </summary>
internal static class NamespaceShape
{
    /// <summary>
    /// True when the unit's only top-level member is a block namespace that nests no other
    /// namespace: a nested one would share the file with the file-scoped form, which is a
    /// compile error.
    /// </summary>
    public static bool IsSoleTopLevelNamespace(
        CompilationUnitSyntax compilationUnit,
        out NamespaceDeclarationSyntax? sole)
    {
        sole
            = null;

        if (compilationUnit
            .Members
            .Count
            != 1)
        {
            return false;
        }

        if (compilationUnit.Members[0] is not NamespaceDeclarationSyntax namespaceDecl)
        {
            return false;
        }

        if (NestsAnotherNamespace(
            namespaceDecl))
        {
            return false;
        }

        sole
            = namespaceDecl;

        return true;
    }

    public static bool NestsAnotherNamespace(
        NamespaceDeclarationSyntax namespaceDecl)
        => namespaceDecl
            .DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Any();
}
