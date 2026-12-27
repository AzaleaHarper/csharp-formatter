using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

public sealed class BranchCheckTests
{
    private static readonly CSharpParseOptions Default
        = CSharpParseOptions.Default;

    private static readonly CSharpParseOptions X
        = Default.WithPreprocessorSymbols("X");

    [Theory]
    [InlineData(
        "class A\n{\n#if X\n    extern\n#endif\n    static int B();\n}\n",
        0)]
    [InlineData(
        "class A\n{\n#if X\n#endif\n    extern static int B();\n}\n",
        1)]
    [InlineData(
        "class A\n{\n#if X\n\n#elif Y\n    int c;\n#else\n#endif\n#if X\n    int b;\n#endif\n}\n",
        2)]
    public void A_Branch_That_Holds_Nothing_Is_Counted_On_Or_Off(
        string text,
        int expected)
    {
        foreach (var options in new[]
            {
                Default,
                X,
                Default.WithPreprocessorSymbols("Y"),
            })
        {
            Assert.Equal(
                expected,
                BranchCheck.EmptyBranches(
                    CSharpSyntaxTree.ParseText(
                        text,
                        options)
                        .GetRoot()));
        }
    }

    [Theory]
    // A keyword moved out of its branch: still C#, and another default configuration.
    [InlineData(
        "extern\n#endif\nstatic int B();",
        "#endif\nextern static int B();",
        "no symbols")]
    // A member moved into a branch: gone with the branch off.
    [InlineData(
        "int a;\n#endif\nint b;",
        "int a;\nint b;\n#endif",
        "no symbols")]
    // The same, of a name that is used elsewhere too.
    [InlineData(
        "int a; int e;\n#endif\nint c = d.a;",
        "int e;\n#endif\nint a; int c = d.a;",
        "no symbols")]
    // A brace the branch closes no more.
    [InlineData(
        "class C\n{\n}\n#endif\nint b;",
        "class C\n{\n#endif\nint b;",
        "X")]
    // Nothing moved: a layout, a changed keyword, a name dropped or brought in everywhere.
    [InlineData(
        "int a;\n#endif\nint b;",
        "private int a;\n\n#endif\nprivate int b;",
        null)]
    [InlineData(
        "int a = c.d;\n#endif\nint b;",
        "int a;\n#endif\nint b = e.f;",
        null)]
    // A source that does not parse with X on says nothing about X.
    [InlineData(
        "int a\n#endif\nint b;",
        "int a c\n#endif\nint b;",
        null)]
    public void Code_That_Leaves_Its_Branch_Is_Noticed(
        string source,
        string formatted,
        string? expected)
        => Assert.Equal(
            expected,
            BranchCheck.Broken(
                $"class A\n{{\n#if X\n{formatted}\n}}\n",
                [
                    Default,
                    X,
                ],
                $"class A\n{{\n#if X\n{source}\n}}\n",
                CancellationToken.None));
}
