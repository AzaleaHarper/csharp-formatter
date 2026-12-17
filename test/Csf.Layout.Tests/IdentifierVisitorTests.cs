using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="IdentifierVisitor"/>: csf renames nothing (spec § 11), so identifiers
/// are reproduced verbatim, the <c>@</c> escape included.
/// </summary>
public class IdentifierVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("foo")]
    [InlineData("UserName")]
    [InlineData("_private")]
    [InlineData("@class")]
    public void Identifier_Renders_Verbatim(
        string source)
    {
        var identifierNameSyntax
            = (IdentifierNameSyntax)SyntaxFactory.ParseExpression(
                source);

        Assert.Equal(
            source,
            _renderer
                .Render(
                    IdentifierVisitor.Build(
                        identifierNameSyntax)));
    }
}
