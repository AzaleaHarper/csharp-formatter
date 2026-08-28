using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Pins the fast-path / fallback contract of <see cref="SimpleNameRendering.TextWithoutTrivia"/>:
/// <list type="bullet">
///   <item>Plain identifier → <see cref="Microsoft.CodeAnalysis.SyntaxToken.Text"/> fast-path,
///     allocation-free, preserves verbatim source spelling including <c>@</c> escapes.</item>
///   <item>Generic name → falls back to the NormalizeWhitespace pipeline so type arguments
///     render correctly.</item>
/// </list>
/// The byte-identical guarantee is independently locked by <c>Csf.GoldenTests</c>; these
/// tests are the unit-level contract pinning.
/// </summary>
public sealed class SimpleNameRenderingTests
{
    [Fact]
    public void Escaped_Identifier_Preserves_The_At_Sign()
    {
        // `@class` is a verbatim identifier — the `@` MUST be kept in the output for
        // the source to round-trip (otherwise the identifier becomes the `class` keyword,
        // which the parser rejects). SyntaxToken.Text keeps the `@`; ValueText strips it.
        var identifierNameSyntax
            = (IdentifierNameSyntax)SyntaxFactory
                .ParseName(
                    "@class");

        Assert
            .Equal(
                "@class",
                SimpleNameRendering
                    .TextWithoutTrivia(
                        identifierNameSyntax));
    }

    [Fact]
    public void Generic_Name_Falls_Back_To_NormalizeWhitespace_Pipeline()
    {
        // The fast path only handles plain identifiers. A generic name carries its own
        // type-argument subtree which must render through NormalizeWhitespace; the helper
        // must take that path for correctness.
        var genericNameSyntax
            = (GenericNameSyntax)SyntaxFactory
                .ParseName(
                    "List<int>");

        Assert
            .Equal(
                "List<int>",
                SimpleNameRendering
                    .TextWithoutTrivia(
                        genericNameSyntax));
    }

    [Fact]
    public void Nested_Generic_Name_Falls_Back_To_NormalizeWhitespace_Pipeline()
    {
        // Confirms the fall-back path handles arbitrary type-argument nesting (the
        // case the fast path can't shortcut).
        var genericNameSyntax
            = (GenericNameSyntax)SyntaxFactory
                .ParseName(
                    "Dictionary<string, List<int>>");

        Assert
            .Equal(
                "Dictionary<string, List<int>>",
                SimpleNameRendering
                    .TextWithoutTrivia(
                        genericNameSyntax));
    }

    [Fact]
    public void Plain_Identifier_Returns_Identifier_Text()
    {
        var identifierNameSyntax
            = (IdentifierNameSyntax)SyntaxFactory
                .ParseName(
                    "Foo");

        Assert
            .Equal(
                "Foo",
                SimpleNameRendering
                    .TextWithoutTrivia(
                        identifierNameSyntax));
    }
}
