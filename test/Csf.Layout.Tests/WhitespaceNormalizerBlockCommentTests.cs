using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// An inline block comment in a node csf renders as normalized text keeps the spacing it
/// was written with. Roslyn's <c>NormalizeWhitespace</c> moved the space after a comment
/// that follows a bracket to before it: <c>F(/* a */ 1)</c> became <c>F( /* a */1)</c>.
/// </summary>
public class WhitespaceNormalizerBlockCommentTests
{
    [Theory]
    [InlineData("F(/* a */ 1)")]
    [InlineData("F(/*a*/1)")]
    [InlineData("F(1 /* b */, 2)")]
    [InlineData("F(1, /* d */ 2)")]
    [InlineData("a + /* g */ b")]
    [InlineData("items[/* first */ 0]")]
    [InlineData("x => Apply(/* keep */ 1, \"text\")")]
    public void An_Inline_Block_Comment_Keeps_Its_Spacing(
        string expression)
    {
        Assert
            .Equal(
                expression,
                NormalizedText
                    .SafeNormalizedText(
                        SyntaxFactory
                            .ParseExpression(
                                expression)));
    }

    [Theory]
    [InlineData(
        "F(1   /* b */   , 2)",
        "F(1 /* b */, 2)")]
    [InlineData(
        "F(   /* a */   1)",
        "F( /* a */ 1)")]
    public void Spaces_Around_An_Inline_Block_Comment_Collapse_To_One_And_None_Before_A_Closer(
        string expression,
        string expected)
    {
        Assert
            .Equal(
                expected,
                NormalizedText
                    .SafeNormalizedText(
                        SyntaxFactory
                            .ParseExpression(
                                expression)));
    }
}
