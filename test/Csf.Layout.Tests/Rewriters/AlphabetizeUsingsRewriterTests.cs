using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeUsingsRewriterTests
{
    [Fact]
    public void Sorts_Aliases_Alphabetically()
    {
        var input
            = "using Zed = System.Int32;\nusing Alpha = System.Object;\n\nclass C { }";

        var output
            = Rewrite(
                input);

        Assert
            .True(
                output
                    .IndexOf(
                        "Alpha",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            """Zed""",
                            StringComparison.Ordinal));
    }

    private static string Rewrite(
        string source)
        => new AlphabetizeUsingsRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

    [Fact]
    public void Sorts_By_Name_When_A_Using_Is_Wrapped_Across_Lines()
    {
        // `N.Cherry`'s name is wrapped across two physical lines. The sort key
        // must be the name itself, not the name plus the embedded wrap newline:
        // a newline (char 10) sorts before any letter, so a wrapped using would
        // be shoved to the front — and once the formatter un-wraps it, the next
        // pass would sort it differently (non-idempotent).
        var input
            = "using N.Apple;\nusing N.\n    Cherry;\nusing N.Banana;\n\nclass C { }";

        var output
            = Rewrite(
                input);

        Assert
            .True(
                output
                    .IndexOf(
                        "Apple",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "Banana",
                            StringComparison.Ordinal),
                "Apple must sort before Banana");

        Assert
            .True(
                output
                    .IndexOf(
                        "Banana",
                        StringComparison.Ordinal)
                    < output
                        .IndexOf(
                            "Cherry",
                            StringComparison.Ordinal),
                "Banana must sort before the line-wrapped Cherry");
    }

    [Fact]
    public void Sorts_Using_Block_System_First()
    {
        var input
            = "using Foo;\nusing System.Text;\nusing System;\n\nclass C { }";

        var output
            = Rewrite(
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

        Assert
            .True(
                idxSystem < idxSystemText);

        Assert
            .True(
                idxSystemText < idxFoo);
    }
}
