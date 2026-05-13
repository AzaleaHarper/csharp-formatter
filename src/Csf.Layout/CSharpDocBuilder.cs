using Csf.Domain;
using Csf.Layout.Rewriters;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout;

/// <summary>
/// Top-level entry: takes a Roslyn <see cref="CompilationUnitSyntax"/> and produces a
/// <see cref="Doc"/> ready for the renderer. Plan 2 scope: usings + file-scoped namespace
/// + every type-level construct (classes / structs / records / interfaces / enums /
/// delegates / nested types) modulo body content (Phase C/D). Throws
/// <see cref="NotImplementedException"/> for unsupported constructs.
/// </summary>
public static class CSharpDocBuilder
{
    /// <summary>
    /// Pre-format syntactic rewrites. Currently runs <see cref="AttributeListSplitter"/>
    /// so <c>[A, B]</c> becomes <c>[A][B]</c> in the tree before layout (spec § 4.6 +
    /// § 4.9). Callers that also run <see cref="Csf.Cli.RoundTripCheck"/> must pass the
    /// REWRITTEN tree to it, not the original — the formatter's output is structurally
    /// equivalent to the rewritten tree, not the original parse.
    /// </summary>
    public static CompilationUnitSyntax Rewrite(CompilationUnitSyntax compilationUnit)
        => AttributeListSplitter.Split(compilationUnit);

    public static Doc Build(CompilationUnitSyntax compilationUnit)
    {
        var sections = new List<Doc>();

        var usingsDoc = UsingsVisitor.Build(compilationUnit.Usings);
        if (usingsDoc is not DocEmpty)
        {
            sections.Add(usingsDoc);
            if (compilationUnit.AttributeLists.Count > 0 || compilationUnit.Members.Count > 0)
            {
                sections.Add(new DocLine(LineMode.Hard));
            }
        }

        // File-scoped attributes (`[assembly: ...]`, `[module: ...]`) live on the
        // compilation unit's AttributeLists collection. They render on their own
        // lines between the usings block and the first member.
        if (compilationUnit.AttributeLists.Count > 0)
        {
            sections.Add(AttributeVisitor.Build(compilationUnit.AttributeLists));
            if (compilationUnit.Members.Count > 0)
            {
                sections.Add(new DocLine(LineMode.Hard));
            }
        }

        foreach (var member in compilationUnit.Members)
        {
            sections.Add(BuildTopLevelMember(member));
        }

        // Plan 2 / Task 23: final pass collapses any adjacent DocBlankLines to one,
        // implementing spec § 4.8's "max one consecutive blank line" rule.
        return BlankLineNormalizer.Normalize(new DocConcat(sections));
    }

    /// <summary>Convenience: parse C# source text and build the Doc directly.</summary>
    public static Doc BuildFromSource(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        return Build(Rewrite(root));
    }

    private static Doc BuildTopLevelMember(MemberDeclarationSyntax member) => member switch
    {
        BaseNamespaceDeclarationSyntax ns => NamespaceVisitor.Build(ns),
        DelegateDeclarationSyntax @delegate => DelegateVisitor.Build(@delegate),
        EnumDeclarationSyntax @enum => EnumVisitor.Build(@enum),
        TypeDeclarationSyntax type => TypeVisitor.Build(type),
        _ => throw new NotImplementedException(
            $"Top-level member kind {member.GetType().Name} is Plan 3+ scope."),
    };
}
