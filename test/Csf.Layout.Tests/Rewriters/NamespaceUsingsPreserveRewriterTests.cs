using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NamespaceUsingsPreserveRewriterTests
{
    [Fact]
    public void Hoists_Namespace_Body_Usings_To_Compilation_Unit()
    {
        const string input
            = """
            namespace X
            {
                using System.Text;
                using System.ComponentModel;

                class C { }
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                input);

        // The two usings now sit on the compilation unit...
        Assert.Equal(
            2,
            compilationUnitSyntax
                .Usings
                .Count);

        // ...and the block namespace no longer carries them.
        var namespaceDeclarationSyntax
            = (NamespaceDeclarationSyntax)compilationUnitSyntax
                .Members[0];

        Assert.Empty(
            namespaceDeclarationSyntax
                .Usings);
    }

    private static CompilationUnitSyntax Rewrite(
        string source)
        => (CompilationUnitSyntax)new NamespaceUsingsPreserveRewriter().Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!;

    [Fact]
    public void Leaves_File_With_No_Namespace_Body_Usings_Alone()
    {
        const string input
            = "namespace X { class C { } }";

        var compilationUnitSyntax
            = Rewrite(
                input);

        Assert.Empty(
            compilationUnitSyntax
                .Usings);
    }

    [Fact]
    public void Leaves_Nested_Namespace_Body_Usings_Alone()
    {
        // A body-level using inside a namespace that nests another namespace
        // resolves relative to the enclosing namespace. Hoisting it onto the
        // compilation unit would change its scope to global and break
        // compilation (CS0246). FileScopedNamespaceRewriter also declines this
        // shape, so the usings must stay put.
        const string input
            = """
            namespace Outer.A
            {
                using B;

                class Consumer { Thing t = new Thing(); }

                namespace B { public class Thing { } }
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                input);

        // No usings hoisted onto the compilation unit...
        Assert.Empty(
            compilationUnitSyntax
                .Usings);

        // ...and the namespace keeps its body-level using.
        var namespaceDeclarationSyntax
            = (NamespaceDeclarationSyntax)compilationUnitSyntax
                .Members[0];

        Assert.Single(
            namespaceDeclarationSyntax
                .Usings);
    }

    [Fact]
    public void Survives_Full_FileScoped_Conversion_Round_Trip()
    {
        // The Plan-3 bug: 75 .Designer.cs files dropped the namespace-body usings
        // and failed the round-trip check. Run BOTH rewriters in pipeline order.
        const string input
            = """
            namespace X
            {
                using System.Text;

                class C { }
            }
            """;

        var hoisted
            = new NamespaceUsingsPreserveRewriter()
                .Visit(
                    CSharpSyntaxTree
                        .ParseText(
                            input)
                        .GetRoot())!;

        var fileScoped
            = new FileScopedNamespaceRewriter()
                .Visit(
                    hoisted)!;

        Assert.Contains(
            "using System.Text;",
            fileScoped
                .ToFullString());

        Assert.Contains(
            "namespace X;",
            fileScoped
                .ToFullString());
    }
}
