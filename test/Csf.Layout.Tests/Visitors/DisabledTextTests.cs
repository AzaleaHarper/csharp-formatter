using Csf.Render;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Disabled text (the code of an inactive <c>#if</c> branch) is never reformatted
/// (spec § 14): it may hold a string literal, so it must survive byte for byte.
/// </summary>
public class DisabledTextTests
{
    [Theory]
    [InlineData("#if NEVER\n\n    void A() { }\n\n#endif\n")]
    [InlineData("#if NEVER\n    void A() { }\n\n\n\n    void B() { }\n#endif\n")]
    [InlineData("#if NEVER\n    void A() { }   \n    const string S = @\"x  \ny\";\n#endif\n")]
    [InlineData("#if NEVER\n    void A() { }\n#else\n    void A()\n    {\n    }\n\n#endif\n")]
    [InlineData("#if NEVER\n\n\n#endif\n")]
    public void Disabled_Text_Is_Kept_Byte_For_Byte(
        string region)
    {
        // A blank line next to a directive, a run of blank lines, trailing spaces: the
        // renderer's text passes changed all three, silently (2026-12-12).
        var source
            = $"class C\n{{\n{region}    void D()\n    {{\n    }}\n}}\n";

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Equal(
                DisabledText(
                    source),
                DisabledText(
                    formatted));
    }

    private static string DisabledText(
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source)
            .GetRoot()
            .DescendantTrivia(
                descendIntoTrivia: true)
            .Single(
                static trivia => trivia
                    .IsKind(
                        SyntaxKind.DisabledTextTrivia))
            .ToFullString();
}
