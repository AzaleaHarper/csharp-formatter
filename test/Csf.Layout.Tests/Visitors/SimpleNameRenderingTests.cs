using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// <see cref="SimpleNameRendering.TextWithoutTrivia"/>: a plain identifier takes the
/// allocation-free <see cref="Microsoft.CodeAnalysis.SyntaxToken.Text"/> fast path, keeping
/// <c>@</c> escapes; a generic name falls back to NormalizeWhitespace so its type arguments
/// render.
/// </summary>
public sealed class SimpleNameRenderingTests
{
    [Fact]
    public void Escaped_Identifier_Preserves_The_At_Sign()
    {
        // `@class` must keep its `@` or it becomes the `class` keyword and the parser rejects it.
        // SyntaxToken.Text keeps the `@`; ValueText strips it.
        var identifierNameSyntax
            = (IdentifierNameSyntax)SyntaxFactory.ParseName(
                "@class");

        Assert.Equal(
            "@class",
            SimpleNameRendering.TextWithoutTrivia(
                identifierNameSyntax));
    }

    [Fact]
    public void Generic_Name_Falls_Back_To_NormalizeWhitespace_Pipeline()
    {
        // A generic name carries a type-argument subtree the fast path cannot render.
        var genericNameSyntax
            = (GenericNameSyntax)SyntaxFactory.ParseName(
                "List<int>");

        Assert.Equal(
            "List<int>",
            SimpleNameRendering.TextWithoutTrivia(
                genericNameSyntax));
    }

    [Fact]
    public void Nested_Generic_Name_Falls_Back_To_NormalizeWhitespace_Pipeline()
    {
        // Nested type arguments are what the fast path cannot shortcut.
        var genericNameSyntax
            = (GenericNameSyntax)SyntaxFactory.ParseName(
                "Dictionary<string, List<int>>");

        Assert.Equal(
            "Dictionary<string, List<int>>",
            SimpleNameRendering.TextWithoutTrivia(
                genericNameSyntax));
    }

    [Fact]
    public void Plain_Identifier_Returns_Identifier_Text()
    {
        var identifierNameSyntax
            = (IdentifierNameSyntax)SyntaxFactory.ParseName(
                "Foo");

        Assert.Equal(
            "Foo",
            SimpleNameRendering.TextWithoutTrivia(
                identifierNameSyntax));
    }
}
