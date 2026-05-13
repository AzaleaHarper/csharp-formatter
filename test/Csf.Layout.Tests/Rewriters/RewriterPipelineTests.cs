using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RewriterPipelineTests
{
    [Fact]
    public void Run_With_No_Rewriters_Is_Identity()
    {
        CompilationUnitSyntax compilationUnitSyntax =
            (CompilationUnitSyntax)CSharpSyntaxTree.ParseText("class C { }").GetRoot();
        RewriterPipeline rewriterPipeline = new(Array.Empty<CSharpSyntaxRewriter>());

        CompilationUnitSyntax result = rewriterPipeline.Run(compilationUnitSyntax);

        Assert.Equal(compilationUnitSyntax.ToFullString(), result.ToFullString());
    }

    [Fact]
    public void Run_With_Default_Pipeline_Splits_Attributes()
    {
        CompilationUnitSyntax compilationUnitSyntax = (CompilationUnitSyntax)CSharpSyntaxTree
            .ParseText("[A, B] class C { }")
            .GetRoot();

        CompilationUnitSyntax result = RewriterPipeline.Default.Run(compilationUnitSyntax);

        ClassDeclarationSyntax classDeclarationSyntax =
            (ClassDeclarationSyntax)result.Members[0];
        Assert.Equal(2, classDeclarationSyntax.AttributeLists.Count);
    }
}
