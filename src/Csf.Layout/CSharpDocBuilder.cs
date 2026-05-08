using Csf.Domain;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout;

/// <summary>
/// Top-level entry: takes a Roslyn <see cref="CompilationUnitSyntax"/> and produces a
/// <see cref="Doc"/> ready for the renderer. Plan 1 scope: usings + file-scoped namespace
/// + empty types. Throws <see cref="NotImplementedException"/> for unsupported constructs.
/// </summary>
public static class CSharpDocBuilder
{
    public static Doc Build(CompilationUnitSyntax compilationUnit)
    {
        var sections = new List<Doc>();

        var usingsDoc = UsingsVisitor.Build(compilationUnit.Usings);
        if (usingsDoc is not DocEmpty)
        {
            sections.Add(usingsDoc);
            if (compilationUnit.Members.Count > 0)
            {
                sections.Add(new DocLine(LineMode.Hard));
            }
        }

        foreach (var member in compilationUnit.Members)
        {
            if (member is BaseNamespaceDeclarationSyntax ns)
            {
                sections.Add(NamespaceVisitor.Build(ns));
            }
            else if (member is TypeDeclarationSyntax type)
            {
                sections.Add(TypeVisitor.Build(type));
            }
            else
            {
                throw new NotImplementedException(
                    $"Top-level member kind {member.GetType().Name} is Plan 2 scope.");
            }
        }

        return new DocConcat(sections);
    }

    /// <summary>Convenience: parse C# source text and build the Doc directly.</summary>
    public static Doc BuildFromSource(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        return Build(root);
    }
}
