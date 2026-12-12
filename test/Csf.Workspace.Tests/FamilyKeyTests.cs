using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class FamilyKeyTests
{
    [Fact]
    public void Of_Differs_For_Methods_With_Different_Signatures()
    {
        Assert
            .NotEqual(
                KeyOfFirstMethod(
                    "class C { void M(int a) { } }"),
                KeyOfFirstMethod(
                    "class C { void M(string a) { } }"));
    }

    private static string KeyOfFirstMethod(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        syntaxTree
                    ]);

        var iMethodSymbol
            = cSharpCompilation
                .GetSemanticModel(
                    syntaxTree)
                .GetDeclaredSymbol(
                    syntaxTree
                        .GetRoot()
                        .DescendantNodes()
                        .OfType<
                            Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
                        .First())!;

        return FamilyKey
            .Of(
                iMethodSymbol);
    }

    [Fact]
    public void Of_Is_Equal_For_The_Same_Method_In_Two_Separate_Compilations()
    {
        const string source
            = "class C { void M(int a, string b) { } }";

        Assert
            .Equal(
                KeyOfFirstMethod(
                    source),
                KeyOfFirstMethod(
                    source));
    }
}
