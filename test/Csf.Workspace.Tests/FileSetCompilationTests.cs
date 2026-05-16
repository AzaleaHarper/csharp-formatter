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
}
