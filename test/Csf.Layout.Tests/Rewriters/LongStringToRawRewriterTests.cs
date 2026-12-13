using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class LongStringToRawRewriterTests
{
    // The raw form would write the character itself, which may be invisible.
    [Theory]
    [InlineData("no\\u00A0break")]
    [InlineData("smile \\U0001F600")]
    [InlineData("letter \\x41")]
    [InlineData("\\\"caf\\u00e9\\\"")]
    public void Leaves_A_Long_String_With_A_Character_Escape_Alone(
        string escaped)
    {
        string longText
            = new(
                'x',
                90);

        var source
            = $"class C {{ string S = \"{longText} {escaped} end\"; }}";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_A_Long_String_Without_Escapes_Alone()
    {
        string longText
            = new(
                'x',
                100);

        var source
            = $"class C {{ string S = \"{longText}\"; }}";

        Assert
            .Equal(
                source,
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Already_Raw_String_Alone()
    {
        string longText
            = new(
                'x',
                100);

        var source
            = $"class C {{ string S = \"\"\"{longText}\"\"\"; }}";

        var output
            = Rewrite(
                source);

        // The raw literal stays exactly one fence — no double rewrite.
        Assert
            .Equal(
                source,
                output);
    }

    [Fact]
    public void Leaves_Interpolated_String_Alone()
    {
        string longText
            = new(
                'x',
                100);

        var output
            = Rewrite(
                $"class C {{ string F(int n) {{ return $\"{longText}{{n}}\"; }} }}");

        Assert
            .DoesNotContain(
                "\"\"\"",
                output);
    }

    [Fact]
    public void Leaves_Multiline_Valued_String_Alone()
    {
        // A long string whose value contains a newline cannot become a single-line
        // raw literal without indentation reasoning — left as-is.
        string longText
            = new(
                'x',
                100);

        var source
            = $"class C {{ string S = \"{longText}\\n\"; }}";

        var output
            = Rewrite(
                source);

        Assert
            .DoesNotContain(
                "\"\"\"",
                output);
    }

    [Fact]
    public void Leaves_Short_String_Alone()
    {
        Assert
            .Contains(
                "\"hi\"",
                Rewrite(
                    "class C { string S = \"hi\"; }"));

        Assert
            .DoesNotContain(
                "\"\"\"",
                Rewrite(
                    "class C { string S = \"hi\"; }"));
    }

    [Fact]
    public void Leaves_Short_String_On_A_Long_Input_Line_Alone()
    {
        // IDEMPOTENCY GUARD. The semantic pipeline runs on the unformatted parse tree,
        // so a literal's input column says nothing about its column in canonical
        // output (the layout engine reflows every line). Here a one-character literal
        // sits far past column 80 on a minified input line, yet it is a SHORT string
        // and must NOT be converted — converting it would make `format` non-idempotent,
        // since a second pass over the reflowed (short) line would not convert it.
        string padding
            = new(
                'x',
                120);

        var source
            = $"class C {{ void M() {{ var {padding} = string.Empty; var s = \"a\"; }} }}";

        Assert
            .DoesNotContain(
                "\"\"\"",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Verbatim_String_Alone()
    {
        string longText
            = new(
                'x',
                100);

        var output
            = Rewrite(
                $"class C {{ string S = @\"{longText}\"; }}");

        Assert
            .DoesNotContain(
                "\"\"\"",
                output);

        Assert
            .Contains(
                "@\"",
                output);
    }

    [Fact]
    public void Picks_A_Fence_Longer_Than_Any_Inner_Quote_Run()
    {
        // 90 'a's then a run of three double quotes inside the value.
        var longText
            = new string ('a', 90) + "\\\"\\\"\\\"end";

        var source
            = $"class C {{ string S = \"{longText}\"; }}";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "\"\"\"\"",
                output); // fence is at least 4 quotes

        var rewrittenTree
            = CSharpSyntaxTree
                .ParseText(
                    output);

        var originalTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        Assert
            .Empty(
                rewrittenTree.GetDiagnostics());

        Assert
            .Equal(
                LiteralValue(
                    originalTree),
                LiteralValue(
                    rewrittenTree));
    }

    [Fact]
    public void Raw_Literal_Preserves_The_Exact_Value()
    {
        // A long escape-heavy string: the raw form must hold the same value.
        var longText
            = new string ('a', 90) + " \\\"quoted\\\" C:\\\\dir\\\\file end";

        var source
            = $"class C {{ string S = \"{longText}\"; }}";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "\"\"\"",
                output);

        // Round-trip: re-parse the rewritten code and compare the literal value.
        var rewrittenTree
            = CSharpSyntaxTree
                .ParseText(
                    output);

        var originalTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        Assert
            .Equal(
                LiteralValue(
                    originalTree),
                LiteralValue(
                    rewrittenTree));
    }

    private static string LiteralValue(
        SyntaxTree tree)
    {
        var syntaxToken
            = tree
                .GetRoot()
                .DescendantTokens()
                .First(
                    t =>
                        t
                            .IsKind(
                                SyntaxKind.StringLiteralToken)
                        || t
                            .IsKind(
                                SyntaxKind.SingleLineRawStringLiteralToken)
                        || t
                            .IsKind(
                                SyntaxKind.MultiLineRawStringLiteralToken));

        return (string)syntaxToken
            .Value!;
    }

    // Her ruling 2026-12-13: a long string turns raw only to drop its escapes.
    [Theory]
    [InlineData(
        "\\\"quoted\\\"",
        "\"quoted\"")]
    [InlineData(
        "C:\\\\dir\\\\file",
        "C:\\dir\\file")]
    [InlineData(
        "it\\'s",
        "it's")]
    public void Rewrites_A_Long_String_Whose_Escapes_The_Raw_Form_Drops(
        string escaped,
        string plain)
    {
        string longText
            = new(
                'x',
                90);

        var output
            = Rewrite(
                $"class C {{ string S = \"{longText} {escaped} end\"; }}");

        Assert
            .Contains(
                $"\"\"\"{longText} {plain} end\"\"\"",
                output);
    }

    private static string Rewrite(
        string source)
        => new LongStringToRawRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();
}
