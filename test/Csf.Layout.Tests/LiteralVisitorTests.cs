using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="LiteralVisitor"/>. Spec § 3 — a literal is an atom, written
/// byte-for-byte as the author wrote it.
/// </summary>
public class LiteralVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("42")]
    [InlineData("3.14")]
    [InlineData("0xFF")]
    [InlineData("\"hello\"")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("'a'")]
    public void Literal_Renders_Token_Text_Verbatim(
        string source)
    {
        var literalExpressionSyntax
            = (LiteralExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    LiteralVisitor.Build(
                        literalExpressionSyntax)));
    }

    [Fact]
    public void Raw_String_Multi_Line_Preserves_Internal_Whitespace()
    {
        var source
            = "\"\"\"\n    line one\n        indented\n    line three\n    \"\"\"";

        var literalExpressionSyntax
            = (LiteralExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    LiteralVisitor.Build(
                        literalExpressionSyntax)));
    }

    // A raw string literal is one LiteralExpressionSyntax whose token text holds the whole
    // delimited block, newlines and indentation included; the visitor writes it verbatim.
    [Fact]
    public void Raw_String_Single_Line_Preserved_Verbatim()
    {
        var source
            = "\"\"\"hello world\"\"\"";

        var literalExpressionSyntax
            = (LiteralExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    LiteralVisitor.Build(
                        literalExpressionSyntax)));
    }

    [Fact]
    public void Raw_String_With_Markdown_Headings_Keeps_Its_Blank_Lines()
    {
        // A line starting with `#` inside a raw string is not a directive: the blank lines around
        // it belong to the string.
        const string source
            = """"
            class C
            {
                const string Doc = """
                    # Title

                    Some text.

                    ## Section
                    """;
            }
            """";

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source));

        Assert.Equal(
            RawStringValue(
                source),
            RawStringValue(
                formatted));
    }

    private static string RawStringValue(
        string source)
        => CSharpSyntaxTree.ParseText(
            source)
            .GetRoot()
            .DescendantTokens()
            .Single(
                static token => token
                    .IsKind(
                        SyntaxKind.MultiLineRawStringLiteralToken))
            .ValueText;

    [Fact]
    public void Utf8_String_Suffix_Preserved()
    {
        var source
            = "\"hello\"u8";

        var literalExpressionSyntax
            = (LiteralExpressionSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    LiteralVisitor.Build(
                        literalExpressionSyntax)));
    }
}
