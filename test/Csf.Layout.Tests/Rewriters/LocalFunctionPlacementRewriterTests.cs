using System;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class LocalFunctionPlacementRewriterTests
{
    [Fact]
    public void Multiple_Helpers_In_First_Use_Order()
    {
        string source = """
            class C
            {
                void F()
                {
                    B();
                    void A() { }
                    A();
                    void B() { }
                }
            }
            """;
        string output = Rewrite(source);
        Assert.True(output.IndexOf("void B()", StringComparison.Ordinal)
                  < output.IndexOf("B();", StringComparison.Ordinal));
        Assert.True(output.IndexOf("void A()", StringComparison.Ordinal)
                  < output.IndexOf("A();", StringComparison.Ordinal));
    }

    [Fact]
    public void Places_Local_Function_Before_First_Use()
    {
        string source = """
            class C
            {
                void F()
                {
                    Helper();
                    void Helper() { }
                }
            }
            """;
        string output = Rewrite(source);
        Assert.True(output.IndexOf("void Helper()", StringComparison.Ordinal)
                  < output.IndexOf("Helper();", StringComparison.Ordinal));
    }

    [Fact]
    public void Unreferenced_Local_Function_At_Tail()
    {
        string source = """
            class C
            {
                void F()
                {
                    int x = 1;
                    void Dead() { }
                }
            }
            """;
        string output = Rewrite(source);
        Assert.True(output.IndexOf("int x = 1", StringComparison.Ordinal)
                  < output.IndexOf("void Dead()", StringComparison.Ordinal));
    }

    private static string Rewrite(string source)
        => new LocalFunctionPlacementRewriter().Visit(
            CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
