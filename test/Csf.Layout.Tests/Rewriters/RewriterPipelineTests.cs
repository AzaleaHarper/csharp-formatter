using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RewriterPipelineTests
{
    [Fact]
    public void Run_With_Default_Pipeline_Splits_Attributes()
    {
        var compilationUnitSyntax = (CompilationUnitSyntax)CSharpSyntaxTree
            .ParseText(
                "[A, B] class C { }")
            .GetRoot();

        var result
            = RewriterPipeline
                .Default
                .Run(
                    compilationUnitSyntax);

        var classDeclarationSyntax = (ClassDeclarationSyntax)result
            .Members[0];

        Assert.Equal(
            2,
            classDeclarationSyntax
                .AttributeLists
                .Count);
    }

    [Fact]
    public void Run_With_No_Rewriters_Is_Identity()
    {
        var compilationUnitSyntax = (CompilationUnitSyntax)CSharpSyntaxTree
            .ParseText(
                "class C { }")
            .GetRoot();

        RewriterPipeline rewriterPipeline = new(
            Array.Empty<CSharpSyntaxRewriter>());

        var result
            = rewriterPipeline
                .Run(
                    compilationUnitSyntax);

        Assert.Equal(
            compilationUnitSyntax
                .ToFullString(),
            result
                .ToFullString());
    }
}
