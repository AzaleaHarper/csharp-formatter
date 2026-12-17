using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CanonicalTodoRewriterTests
{
    [Theory]
    [InlineData(
        "// todo: fix this",
        "// TODO: fix this")]
    [InlineData(
        "//FIXME bug",
        "// FIXME bug")]
    [InlineData(
        "// Hack: workaround",
        "// HACK: workaround")]
    [InlineData(
        "// xxx remove later",
        "// XXX remove later")]
    [InlineData(
        "// TODO already canon",
        "// TODO already canon")]
    [InlineData(
        "// note: ignored",
        "// note: ignored")] // non-marker comments untouched
    [InlineData(
        "// todos: a list",
        "// todos: a list")] // marker must not match a word prefix
    [InlineData(
        "// hacky but works",
        "// hacky but works")]
    public void Normalises_Marker(
        string input,
        string expected)
    {
        var source
            = $$"""
            class C
            {
                {{input}}
                void Foo() { }
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                source);

        Assert
            .Contains(
                expected,
                compilationUnitSyntax
                    .ToFullString());

        Assert
            .DoesNotContain(
                input
                    .Replace(
                        expected,
                        "DROP"),
                compilationUnitSyntax
                    .ToFullString());
    }

    [Theory]
    [InlineData(
        "/// todo: document this",
        "/// TODO: document this")]
    [InlineData(
        "/* fixme: in a block */",
        "/* FIXME: in a block */")]
    public void Normalises_Marker_In_Doc_And_Block_Comments(
        string input,
        string expected)
    {
        var source
            = $$"""
            class C
            {
                {{input}}
                void Foo() { }
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                source);

        Assert
            .Contains(
                expected,
                compilationUnitSyntax
                    .ToFullString());
    }

    private static CompilationUnitSyntax Rewrite(
        string source)
        => (CompilationUnitSyntax)new CanonicalTodoRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot());
}
