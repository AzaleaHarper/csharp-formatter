using System;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeUsingsRewriterTests
{
    [Fact]
    public void Sorts_Aliases_Alphabetically()
    {
        string input = "using Zed = System.Int32;\nusing Alpha = System.Object;\n\nclass C { }";
        string output = Rewrite(input);
        Assert.True(output.IndexOf("Alpha", StringComparison.Ordinal)
                  < output.IndexOf("Zed", StringComparison.Ordinal));
    }

    [Fact]
    public void Sorts_Using_Block_System_First()
    {
        string input = "using Foo;\nusing System.Text;\nusing System;\n\nclass C { }";
        string output = Rewrite(input);
        int idxSystem = output.IndexOf("using System;", StringComparison.Ordinal);
        int idxSystemText = output.IndexOf("using System.Text;", StringComparison.Ordinal);
        int idxFoo = output.IndexOf("using Foo;", StringComparison.Ordinal);
        Assert.True(idxSystem < idxSystemText);
        Assert.True(idxSystemText < idxFoo);
    }

    private static string Rewrite(string source)
        => new AlphabetizeUsingsRewriter().Visit(
            CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
