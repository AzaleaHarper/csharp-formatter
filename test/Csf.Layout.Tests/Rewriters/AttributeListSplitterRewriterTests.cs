using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AttributeListSplitterRewriterTests
{
    [Fact]
    public void Keeps_Every_Comment_Once_With_Its_Attribute()
    {
        var output
            = Split(
                "class C {\n    [A, // why\n     // about B\n     B, /* c: */ C] // after\n    int X;\n}");

        Assert
            .Matches(
                @"\[A\] // why\s+// about B\s*\[B\]\s+/\* c: \*/ \[C\] // after",
                output);
    }

    private static string Split(
        string source)
        => AttributeListSplitterRewriter
            .Split(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

    [Fact]
    public void Keeps_The_Doc_Comment_Above_The_Member()
    {
        // Before 2026-12-12 the split lists were built fresh, so everything above the
        // member's first `[` (its doc comment) was silently deleted.
        var output
            = Split(
                "class C {\n    /// <summary>The value.</summary>\n    // and a note\n    [A, B]\n    int X;\n}");

        Assert
            .Contains(
                "/// <summary>The value.</summary>",
                output);

        Assert
            .Contains(
                "// and a note",
                output);
    }

    [Fact]
    public void Splits_One_List_Per_Attribute_Keeping_The_Target()
    {
        var output
            = Split(
                "class C { [return: A, B] int M() => 1; }");

        Assert
            .Contains(
                "[return: A]",
                output);

        Assert
            .Contains(
                "[return: B]",
                output);
    }
}
