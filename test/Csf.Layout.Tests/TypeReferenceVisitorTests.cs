using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TypeReferenceVisitor"/>. Spec § 4.3 — generic args
/// fits-or-chop (NOT chop_always); other type forms render inline since they
/// are single-token in practice. Plan 2 / Task 20.
/// </summary>
public class TypeReferenceVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "int",
        "int")]
    [InlineData(
        "List<int>",
        "List<int>")]
    [InlineData(
        "Dictionary<string, int>",
        "Dictionary<string, int>")]
    [InlineData(
        "int?",
        "int?")]
    [InlineData(
        "int[]",
        "int[]")]
    public void Build_Returns_Doc_Rendering_Same_As_Render(
        string source,
        string expected)
    {
        var typeSyntax
            = SyntaxFactory
                .ParseTypeName(
                    source);

        Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        TypeReferenceVisitor
                            .Build(
                                typeSyntax)));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("System.Int32")]
    [InlineData("List<int>")]
    [InlineData("Dictionary<string, int>")]
    [InlineData("int?")]
    [InlineData("int[]")]
    [InlineData("int[,]")]
    [InlineData("int[][]")]
    [InlineData("int*")]
    [InlineData("(int, string)")]
    [InlineData("(int X, string Y)")]
    public void Render_Produces_Canonical_Inline_Text(
        string source)
    {
        var typeSyntax
            = SyntaxFactory
                .ParseTypeName(
                    source);

        Assert
            .Equal(
                source,
                TypeReferenceVisitor
                    .Render(
                        typeSyntax));
    }
}
