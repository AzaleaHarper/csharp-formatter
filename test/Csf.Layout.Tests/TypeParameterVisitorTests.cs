using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TypeParameterVisitor"/>. Plan 2 / Task 20 — central
/// renderer for type-parameter declaration lists (<c>&lt;T, U&gt;</c>) on classes,
/// structs, records, methods, and delegates.
/// </summary>
public class TypeParameterVisitorTests
{
    [Fact]
    public void Null_List_Renders_As_Empty_String()
    {
        Assert
            .Equal(
                "",
                TypeParameterVisitor
                    .Render(
                        null));
    }

    [Theory]
    [InlineData("<T>")]
    [InlineData("<T, U>")]
    [InlineData("<TKey, TValue, TResult>")]
    [InlineData("<in T>")]
    [InlineData("<out T>")]
    [InlineData("<in TIn, out TOut>")]
    public void Renders_Canonical_Inline_Form(
        string source)
    {
        var typeParameterListSyntax
            = ParseListFromClass(
                source);

        Assert
            .Equal(
                source,
                TypeParameterVisitor
                    .Render(
                        typeParameterListSyntax));
    }

    private static TypeParameterListSyntax ParseListFromClass(
        string typeParameters)
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    $"class C{typeParameters} {{ }}")!;

        return classDeclarationSyntax
            .TypeParameterList!;
    }
}
