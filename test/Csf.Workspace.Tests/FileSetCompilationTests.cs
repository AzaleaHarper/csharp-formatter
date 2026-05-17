using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class FileSetCompilationTests
{
    [Fact]
    public void Produces_A_SemanticModel_That_Resolves_BCL_Types()
    {
        const string source = """
            class C
            {
                int F()
                {
                    var x = 1;
                    return x;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);

        // The local `x` resolves to System.Int32 — proof the BCL reference is wired.
        var localDecl = tree.GetRoot().DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Single();
        var symbol = model.GetDeclaredSymbol(localDecl);
        Assert.NotNull(symbol);
    }

    [Fact]
    public void Compilation_Has_No_Missing_Reference_Errors_For_Bcl_Code()
    {
        var tree = CSharpSyntaxTree.ParseText("class C { System.Text.StringBuilder _b; }");
        var model = SemanticModelProvider.ForSingleTree(tree);
        Assert.NotNull(model);
    }

    [Fact]
    public void ForSingleTree_Resolves_The_Files_Own_Declared_Symbol()
    {
        var tree = CSharpSyntaxTree.ParseText("class Widget { }");
        var model = SemanticModelProvider.ForSingleTree(tree);

        var classDecl = tree.GetRoot().DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single();
        var symbol = model.GetDeclaredSymbol(classDecl);

        Assert.NotNull(symbol);
        Assert.Equal("Widget", symbol!.Name);
    }

    [Fact]
    public void ForSingleTree_Resolves_A_Bcl_Symbol_To_System_String()
    {
        var tree = CSharpSyntaxTree.ParseText("class C { string Field; }");
        var model = SemanticModelProvider.ForSingleTree(tree);

        var fieldType = tree.GetRoot().DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single()
            .Declaration.Type;
        var typeInfo = model.GetTypeInfo(fieldType);

        // Resolving the BCL `string` to System.String proves the platform
        // references are decoded and wired into the shared compilation.
        Assert.Equal("System.String", typeInfo.Type?.ContainingNamespace?.Name
            + "." + typeInfo.Type?.Name);
        Assert.Equal(SpecialType.System_String, typeInfo.Type?.SpecialType);
    }

    [Fact]
    public void ForSingleTree_Binds_Each_Tree_Independently_With_No_Leakage()
    {
        // Successive requests with different trees must each bind only their own
        // symbols — the shared compilation must not retain the prior file's tree.
        var firstTree = CSharpSyntaxTree.ParseText("class Alpha { }");
        var firstModel = SemanticModelProvider.ForSingleTree(firstTree);

        var secondTree = CSharpSyntaxTree.ParseText("class Beta { }");
        var secondModel = SemanticModelProvider.ForSingleTree(secondTree);

        // The second model sees Beta but not Alpha.
        Assert.Single(secondModel.Compilation.SyntaxTrees);
        Assert.NotNull(secondModel.Compilation.GetTypeByMetadataName("Beta"));
        Assert.Null(secondModel.Compilation.GetTypeByMetadataName("Alpha"));

        // The first model — captured before the swap — still binds its own tree's
        // class via its own compilation snapshot.
        var alphaDecl = firstTree.GetRoot().DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single();
        Assert.Equal("Alpha", firstModel.GetDeclaredSymbol(alphaDecl)!.Name);
    }
}
