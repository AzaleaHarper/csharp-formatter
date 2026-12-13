using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class TrailingCommaComplexInitializerTests
{
    [Fact]
    public void Does_Not_Add_Comma_Inside_Complex_Element_Initializer()
    {
        // `{ 1, 2 }` is a ComplexElementInitializerExpression — a trailing comma
        // there (`{ 1, 2, }`) is a CS1525 parse error.
        const string input
            = """
            class C
            {
                System.Collections.Generic.Dictionary<int, int> _map = new()
                {
                    { 1, 2 },
                    { 3, 4 }
                };
            }
            """;

        var compilationUnitSyntax
            = Rewrite(
                input);

        var output
            = compilationUnitSyntax
                .ToFullString();

        // The OUTER dictionary initializer still gets its trailing comma...
        Assert
            .Contains(
                "{3,4},",
                output
                    .Replace(
                        "\n",
                        "")
                    .Replace(
                        " ",
                        ""));

        // ...but the complex element pairs do NOT.
        Assert
            .DoesNotContain(
                "{ 1, 2, }",
                output);

        Assert
            .DoesNotContain(
                "{ 3, 4, }",
                output);

        // The rewritten tree must still parse with no errors.
        var parseErrorCount
            = CSharpSyntaxTree
                .ParseText(
                    output)
                .GetDiagnostics()
                .Count(
                    d =>
                        d
                            .Severity
                            == Microsoft
                                .CodeAnalysis
                                .DiagnosticSeverity
                                .Error);

        Assert
            .Equal(
                0,
                parseErrorCount);
    }

    [Fact]
    public void Still_Adds_Comma_To_Ordinary_Collection_Initializer()
    {
        const string input
            = "class C { int[] _xs = new[] { 1, 2, 3 }; }";

        var compilationUnitSyntax
            = Rewrite(
                input);

        Assert
            .Contains(
                "3,",
                compilationUnitSyntax.ToFullString());
    }

    private static CompilationUnitSyntax Rewrite(
        string source)
        => (CompilationUnitSyntax)new TrailingCommaRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot());
}
