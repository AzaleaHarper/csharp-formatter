using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RegionStripRewriterTests
{
    [Fact]
    public void Preserves_Other_Preprocessor_Directives()
    {
        const string input
            = """
            #nullable enable
            #if DEBUG
            class C { }
            #endif
            """;

        var compilationUnitSyntax
            = Rewrite(
                input);

        var output
            = compilationUnitSyntax
                .ToFullString();

        Assert.Contains(
            "#nullable enable",
            output);

        Assert.Contains(
            "#if DEBUG",
            output);

        Assert.Contains(
            "#endif",
            output);
    }

    private static CompilationUnitSyntax Rewrite(
        string source)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        return (CompilationUnitSyntax)new RegionStripRewriter()
            .Visit(
                compilationUnitSyntax)!;
    }

    [Fact]
    public void Removes_Region_And_Endregion_Directives()
    {
        const string input
            = """
            class C
            {
                #region Helpers
                void Foo() { }
                #endregion
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                input);

        var output
            = compilationUnitSyntax
                .ToFullString();

        Assert.DoesNotContain(
            "#region",
            output);

        Assert.DoesNotContain(
            "#endregion",
            output);

        // The member is preserved.
        Assert.Contains(
            "void Foo()",
            output);
    }
}
