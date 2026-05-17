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
        var input = "using Zed = System.Int32;\nusing Alpha = System.Object;\n\nclass C { }";

        var output = Rewrite(
            input);

        Assert.True(
            output.IndexOf("Alpha", StringComparison.Ordinal) < output.IndexOf("""Zed""", StringComparison.Ordinal));
    }

    private static string Rewrite(
        string source)
        => new AlphabetizeUsingsRewriter()
            .Visit(
                CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot())!
            .ToFullString();

    [Fact]
    public void Sorts_Using_Block_System_First()
    {
        var input = "using Foo;\nusing System.Text;\nusing System;\n\nclass C { }";

        var output = Rewrite(
            input);

        var idxSystem
            = output
                .IndexOf(
                    "using System;",
                    StringComparison.Ordinal);

        var idxSystemText
            = output
                .IndexOf(
                    "using System.Text;",
                    StringComparison.Ordinal);

        var idxFoo
            = output
                .IndexOf(
                    "using Foo;",
                    StringComparison.Ordinal);

        Assert.True(
            idxSystem < idxSystemText);

        Assert.True(
            idxSystemText < idxFoo);
    }
}
