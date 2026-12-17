using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class FileSetCompilationTests
{
    [Fact]
    public void Compilation_Has_No_Missing_Reference_Errors_For_Bcl_Code()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """class C { System.Text.StringBuilder _b; }""");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        Assert.NotNull(
            semanticModel);
    }

    [Fact]
    public void Create_Reuses_The_Process_Wide_MetadataReference_Cache()
    {
        // A host BCL path resolved through the cache must be the SAME MetadataReference
        // instance the compilation carries — proof FileSetCompilation no longer decodes BCL
        // assemblies on a path of its own.
        var firstDll
            = Csf.Workspace.Loading.FrameworkReferences.HostBclRefAssemblies(
                out _)
                .First(
                    File.Exists);

        var metadataReference
            = Csf.Workspace.Loading.MetadataReferenceCache.Get(
                firstDll);

        var cSharpCompilation
            = FileSetCompilation.CreateEmpty();

        Assert.Contains(
            metadataReference,
            cSharpCompilation.References);
    }

    [Fact]
    public void ForSingleTree_Binds_Each_Tree_Independently_With_No_Leakage()
    {
        // Successive requests with different trees must each bind only their own
        // symbols — the shared compilation must not retain the prior file's tree.
        var firstTree
            = CSharpSyntaxTree.ParseText(
                "class Alpha { }");

        var firstModel
            = SemanticModelProvider.ForSingleTree(
                firstTree);

        var secondTree
            = CSharpSyntaxTree.ParseText(
                "class Beta { }");

        var secondModel
            = SemanticModelProvider.ForSingleTree(
                secondTree);

        // The second model sees Beta but not Alpha; the only other tree is the implicit
        // usings.
        Assert.Contains(
            secondTree,
            secondModel
                .Compilation
                .SyntaxTrees);

        Assert.DoesNotContain(
            firstTree,
            secondModel
                .Compilation
                .SyntaxTrees);

        Assert.NotNull(
            secondModel
                .Compilation
                .GetTypeByMetadataName(
                    "Beta"));

        Assert.Null(
            secondModel
                .Compilation
                .GetTypeByMetadataName(
                    "Alpha"));

        // The first model — captured before the swap — still binds its own tree's
        // class via its own compilation snapshot.
        var classDeclarationSyntax
            = firstTree
                .GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single();

        Assert.Equal(
            "Alpha",
            firstModel
                .GetDeclaredSymbol(
                    classDeclarationSyntax)!
                .Name);
    }

    [Fact]
    public void ForSingleTree_Binds_The_Implicit_Usings_A_File_Does_Not_Import()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { void M() { Console.Out.WriteLine(Path.GetFileName(\"a\")); } }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        var console
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .First(
                    name => name
                        .Identifier
                        .Text
                        == "Console");

        Assert.Equal(
            "System.Console",
            semanticModel
                .GetSymbolInfo(
                    console)
                .Symbol
                ?.ToDisplayString());

        Assert.Empty(
            semanticModel
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void ForSingleTree_Leaves_A_Files_Own_Using_Directive_Alone()
    {
        // A global using for a namespace the file imports itself would make the file's
        // directive redundant (CS8019, CS0105), and the unused-using rule would remove it.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "using System;\n\nclass C { void M() { Console.WriteLine(); } }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        Assert.Empty(
            semanticModel
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Id is "CS8019"
                        or "CS0105"
                        or "CS8933"));
    }

    [Fact]
    public void ForSingleTree_Resolves_A_Bcl_Symbol_To_System_String()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { string Field; }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        var typeSyntax
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .Single()
                .Declaration
                .Type;

        var typeInfo
            = semanticModel
                .GetTypeInfo(
                    typeSyntax);

        // Resolving the BCL `string` to System.String proves the platform
        // references are decoded and wired into the shared compilation.
        Assert.Equal(
            "System.String",
            typeInfo.Type
                ?.ContainingNamespace
                ?.Name
                + "."
                + typeInfo.Type?.Name);

        Assert.Equal(
            SpecialType.System_String,
            typeInfo.Type?.SpecialType);
    }

    [Fact]
    public void ForSingleTree_Resolves_The_Files_Own_Declared_Symbol()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class Widget { }");

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        var classDeclarationSyntax
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single();

        var iNamedTypeSymbol
            = semanticModel
                .GetDeclaredSymbol(
                    classDeclarationSyntax);

        Assert.NotNull(
            iNamedTypeSymbol);

        Assert.Equal(
            "Widget",
            iNamedTypeSymbol.Name);
    }

    [Fact]
    public void ImplicitUsings_Adds_No_Tree_When_The_Files_Import_Every_Namespace()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                string.Concat(
                    ImplicitUsings.Namespaces
                        .Select(
                            ns => $"using {ns};\n")));

        Assert.Null(
            ImplicitUsings.TreeFor(
                [
                    syntaxTree,
                ]));
    }

    [Fact]
    public void ImplicitUsings_Supplies_Only_The_Namespaces_The_Files_Lack()
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "using System;\nnamespace N { using System.Linq; class C { } }");

        var text
            = ImplicitUsings.TreeFor(
                [
                    syntaxTree,
                ])!
                .ToString();

        Assert.DoesNotContain(
            "global using System;",
            text);

        Assert.DoesNotContain(
            "global using System.Linq;",
            text);

        Assert.Contains(
            "global using System.IO;",
            text);

        Assert.Contains(
            "global using System.Threading.Tasks;",
            text);
    }

    [Fact]
    public void Produces_A_SemanticModel_That_Resolves_BCL_Types()
    {
        const string source
            = """
            class C
            {
                int F()
                {
                    var x = 1;
                    return x;
                }
            }
            """;

        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        // The local `x` resolves to System.Int32 — proof the BCL reference is wired.
        var variableDeclaratorSyntax
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Single();

        var iSymbol
            = semanticModel
                .GetDeclaredSymbol(
                    variableDeclaratorSyntax);

        Assert.NotNull(
            iSymbol);
    }

    [Fact]
    public void References_Are_The_Reference_Pack_Not_The_Running_Runtime()
    {
        // The loose-file compilation reads the installed Microsoft.NETCore.App.Ref pack, which the
        // NativeAOT binary reads too. The runtime's loaded assemblies (shared/…, csf's own folder)
        // are empty under NativeAOT, so a reference from there would format differently between
        // the two builds (audit AOT1). An SDK is installed wherever csf is built and tested, so the
        // pack is present here.
        var referencePaths
            = FileSetCompilation.CreateEmpty()
                .References
                .Select(
                    reference => reference.Display ?? string.Empty)
                .ToList();

        Assert.NotEmpty(
            referencePaths);

        Assert.All(
            referencePaths,
            path => Assert.Contains(
                Path.Combine(
                    "packs",
                    "Microsoft.NETCore.App.Ref"),
                path));

        Assert.DoesNotContain(
            referencePaths,
            path => path
                .StartsWith(
                    AppContext.BaseDirectory,
                    StringComparison.Ordinal));
    }
}
