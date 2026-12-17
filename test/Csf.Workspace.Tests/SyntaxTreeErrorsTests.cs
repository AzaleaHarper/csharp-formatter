using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="SyntaxTreeErrors.HasError"/> is the one definition of a parse-broken tree every
/// workspace pass shares: a diagnostic of severity Error, and nothing less.
/// </summary>
public sealed class SyntaxTreeErrorsTests
{
    [Fact]
    public void HasError_Is_False_For_A_Tree_That_Parses_Clean()
        => Assert
            .False(
                SyntaxTreeErrors
                    .HasError(
                        CSharpSyntaxTree
                            .ParseText(
                                "class C { void M() { } }")));

    [Fact]
    public void HasError_Is_False_For_A_Tree_Whose_Only_Diagnostic_Is_A_Warning()
    {
        // `#warning` is reported by the parser itself, so the tree carries a diagnostic the
        // predicate must look past: it is a warning, not an error.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "#warning still compiles\nclass C { }");

        Assert
            .NotEmpty(
                syntaxTree
                    .GetDiagnostics());

        Assert
            .False(
                SyntaxTreeErrors
                    .HasError(
                        syntaxTree));
    }

    [Fact]
    public void HasError_Is_True_For_A_Tree_With_A_Parse_Error()
        => Assert
            .True(
                SyntaxTreeErrors
                    .HasError(
                        CSharpSyntaxTree
                            .ParseText(
                                "class C { void M() { }")));
}
