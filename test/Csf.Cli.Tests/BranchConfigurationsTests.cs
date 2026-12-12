using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Tests for <see cref="BranchConfigurations"/>: the symbol sets that, after the default
/// configuration (no symbols defined), turn on every <c>#if</c> / <c>#elif</c> /
/// <c>#else</c> branch, the smallest set first.
/// </summary>
public sealed class BranchConfigurationsTests
{
    [Theory]
    [InlineData(
        "class C { }",
        "")]
    [InlineData(
        "#if A\nclass C { }\n#endif",
        "A")]
    [InlineData(
        "#if A\nclass C { }\n#elif B\nclass D { }\n#else\nclass E { }\n#endif",
        "A | B")]
    [InlineData(
        "#if A && B\nclass C { }\n#endif",
        "A,B")]
    [InlineData(
        "#if A || B\nclass C { }\n#endif",
        "A")]
    [InlineData(
        "#if !A\nclass C { }\n#endif",
        "")]
    [InlineData(
        "#if !A\nclass C { }\n#else\nclass D { }\n#endif",
        "A")]
    [InlineData(
        "#if B\n#if A\nclass C { }\n#endif\n#endif",
        "B | A,B")]
    [InlineData(
        "#if A == B\nclass C { }\n#else\nclass D { }\n#endif",
        "A")]
    [InlineData(
        "#if false\nclass C { }\n#endif",
        "")]
    [InlineData(
        "#if A && !A\nclass C { }\n#endif",
        "")]
    [InlineData(
        "#if DEBUG\nclass C { }\n#endif\n#if DEBUG\nclass D { }\n#endif",
        "DEBUG")]
    public void Turns_On_Every_Branch_That_Can_Be_On_With_The_Fewest_Symbols(
        string source,
        string expected)
    {
        var sets
            = BranchConfigurations
                .For(
                    CSharpSyntaxTree
                        .ParseText(
                            source)
                        .GetRoot());

        Assert
            .Equal(
                expected,
                string
                    .Join(
                        " | ",
                        sets
                            .Select(set => string.Join(",", set))));
    }
}
