using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="IdentifierVisitor"/>. Spec § 4.2 — identifiers are reproduced
/// verbatim, including the verbatim <c>@</c> escape. Plan 2 / Task 15.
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
            = (IdentifierNameSyntax)SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                source,
                _renderer
                    .Render(
                        IdentifierVisitor
                            .Build(
                                identifierNameSyntax)));
    }
}
