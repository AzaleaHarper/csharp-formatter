using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Tests for <see cref="BranchConfigurations"/>: the symbol sets that turn on every
/// <c>#if</c> / <c>#elif</c> / <c>#else</c> branch the configurations given leave off (no
/// symbols defined, or a file's compilations), the smallest change first.
/// </summary>
public sealed class BranchConfigurationsTests
{
    [Fact]
    public void A_Branch_Another_Compilation_Turns_On_Needs_No_Set()
    {
        var sets
            = SetsFor(
                "#if NET9\nclass C { }\n#endif",
                [
                    "NET10"
                ],
                [
                    "NET9"
                ]);

        Assert
            .Empty(
                sets);
    }

    [Fact]
    public void A_Branch_Off_Under_A_Defined_Symbol_Is_Turned_On_By_Undefining_It()
    {
        var sets
            = SetsFor(
                "#if !DEBUG\nclass C { }\n#endif",
                [
                    "DEBUG"
                ]);

        Assert
            .Empty(
                Assert
                    .Single(
                        sets));
    }

    [Fact]
    public void A_Set_Keeps_The_Symbols_The_Compilation_Defines()
    {
        var sets
            = SetsFor(
                "#if QA\nclass C { }\n#endif",
                [
                    "DEBUG",
                    "TRACE"
                ]);

        Assert
            .Equal(
                [
                    "DEBUG",
                    "QA",
                    "TRACE"
                ],
                Assert
                    .Single(
                        sets));
    }

    private static IReadOnlyList<IReadOnlyList<string>> SetsFor(
        string source,
        params string[][] compiledUnder)
        => BranchConfigurations
            .For(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot(),
                compiledUnder
                    .Select(
                        symbols => (IReadOnlySet<string>)new HashSet<string>(
                            symbols,
                            StringComparer.Ordinal))
                    .ToList());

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
                            .Select(
                                set => string
                                    .Join(
                                        ",",
                                        set))));
    }
}
