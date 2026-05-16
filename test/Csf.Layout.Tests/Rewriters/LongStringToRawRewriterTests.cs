using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class LongStringToRawRewriterTests
{
    [Fact]
    public void Rewrites_Over_Length_String_To_Raw_Literal()
    {
        string longText = new string('x', 100);
        string output = Rewrite($"class C {{ string S = \"{longText}\"; }}");
        Assert.Contains("\"\"\"", output);
        Assert.Contains(longText, output);
    }

    [Fact]
    public void Leaves_Short_String_Alone()
    {
        Assert.Contains("\"hi\"", Rewrite("class C { string S = \"hi\"; }"));
        Assert.DoesNotContain("\"\"\"", Rewrite("class C { string S = \"hi\"; }"));
    }

    [Fact]
    public void Raw_Literal_Preserves_The_Exact_Value()
    {
        // A long escape-heavy string: the raw form must hold the same value.
        string longText = new string('a', 90) + "\\t\\\"quoted\\\"";
        string source = $"class C {{ string S = \"{longText}\"; }}";
        string output = Rewrite(source);

        // Round-trip: re-parse the rewritten code and compare the literal value.
        var rewrittenTree = CSharpSyntaxTree.ParseText(output);
        var originalTree = CSharpSyntaxTree.ParseText(source);
        Assert.Equal(LiteralValue(originalTree), LiteralValue(rewrittenTree));
    }

    [Fact]
    public void Picks_A_Fence_Longer_Than_Any_Inner_Quote_Run()
    {
        // 90 'a's then a run of three double quotes inside the value.
        string longText = new string('a', 90) + "\\\"\\\"\\\"end";
        string source = $"class C {{ string S = \"{longText}\"; }}";
        string output = Rewrite(source);

        Assert.Contains("\"\"\"\"", output); // fence is at least 4 quotes
        var rewrittenTree = CSharpSyntaxTree.ParseText(output);
        var originalTree = CSharpSyntaxTree.ParseText(source);
        Assert.Empty(rewrittenTree.GetDiagnostics());
        Assert.Equal(LiteralValue(originalTree), LiteralValue(rewrittenTree));
    }

    [Fact]
    public void Leaves_Verbatim_String_Alone()
    {
        string longText = new string('x', 100);
        string output = Rewrite($"class C {{ string S = @\"{longText}\"; }}");
        Assert.DoesNotContain("\"\"\"", output);
        Assert.Contains("@\"", output);
    }

    [Fact]
    public void Leaves_Interpolated_String_Alone()
    {
        string longText = new string('x', 100);
        string output = Rewrite($"class C {{ string F(int n) {{ return $\"{longText}{{n}}\"; }} }}");
        Assert.DoesNotContain("\"\"\"", output);
    }

    [Fact]
    public void Leaves_Already_Raw_String_Alone()
    {
        string longText = new string('x', 100);
        string source = $"class C {{ string S = \"\"\"{longText}\"\"\"; }}";
        string output = Rewrite(source);
        // The raw literal stays exactly one fence — no double rewrite.
        Assert.Equal(source, output);
    }

    [Fact]
    public void Leaves_Multiline_Valued_String_Alone()
    {
        // A long string whose value contains a newline cannot become a single-line
        // raw literal without indentation reasoning — left as-is.
        string longText = new string('x', 100);
        string source = $"class C {{ string S = \"{longText}\\n\"; }}";
        string output = Rewrite(source);
        Assert.DoesNotContain("\"\"\"", output);
    }

    private static string LiteralValue(SyntaxTree tree)
    {
        var literal = tree.GetRoot().DescendantTokens()
            .First(t => t.IsKind(SyntaxKind.StringLiteralToken)
                || t.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                || t.IsKind(SyntaxKind.MultiLineRawStringLiteralToken));
        return (string)literal.Value!;
    }

    private static string Rewrite(string source)
        => new LongStringToRawRewriter()
            .Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
