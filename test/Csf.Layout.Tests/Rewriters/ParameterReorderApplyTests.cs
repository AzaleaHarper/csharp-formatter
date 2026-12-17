using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

// ParameterReorder.Apply's raw text is what a caller file outside the formatting scope
// gets, so these compare it exactly: whitespace stays with the slots, comments travel
// with their element. Every case reverses the list.
public sealed class ParameterReorderApplyTests
{
    [Fact]
    public void A_Call_Keeps_Its_Comments_With_Their_Arguments()
    {
        var list
            = SyntaxFactory
                .ParseArgumentList(
                    "(\n    1, // one\n    2,\n    0)");

        Assert
            .Equal(
                "(\n    0,\n    2,\n    1 // one\n    )",
                list
                    .WithArguments(
                        ParameterReorder
                            .Apply(
                                list
                                    .Arguments,
                                Reversal(
                                    list
                                        .Arguments
                                        .Count)))
                    .ToFullString());
    }

    [Theory]
    // No comments: each slot keeps its layout.
    [InlineData(
        "(int b,\n    int a)",
        "(int a,\n    int b)")]
    [InlineData(
        "(int b,\n          int a)",
        "(int a,\n          int b)")]
    [InlineData(
        "(\n    int b,\n    int a\n)",
        "(\n    int a,\n    int b\n)")]
    [InlineData(
        "(int c, int b, int a)",
        "(int a, int b, int c)")]
    // A line comment after a comma follows its own parameter; in the last slot it ends
    // the parameter's line and the list closes on the next line.
    [InlineData(
        "(int b, // about b\n int a)",
        "(int a,\n int b // about b\n )")]
    [InlineData(
        "(\n    int b, // about b\n    int a\n)",
        "(\n    int a,\n    int b // about b\n)")]
    // The parameter landing first keeps its comment after the comma that now follows it.
    [InlineData(
        "(\n    int b,\n    int a // about a\n)",
        "(\n    int a, // about a\n    int b\n)")]
    // Roslyn parks a comment written before the comma on the parameter itself.
    [InlineData(
        "(int b // about b\n, int a)",
        "(int a\n, int b // about b\n)")]
    // A comment on its own line before a comma belongs to the parameter above it.
    [InlineData(
        "(int b\n // about b\n , int a)",
        "(int a\n , int b // about b\n)")]
    // An inline label after a comma belongs to the parameter after it.
    [InlineData(
        "(int c, /* b: */ int b, int a)",
        "(int a, /* b: */ int b, int c)")]
    // A comment line above a parameter moves with it.
    [InlineData(
        "(\n    int b,\n    // about a\n    int a)",
        "(\n    // about a\n    int a,\n    int b)")]
    public void Parameters_Keep_Their_Comments_And_The_List_Its_Layout(
        string parameterList,
        string expected)
    {
        var list
            = SyntaxFactory
                .ParseParameterList(
                    parameterList);

        Assert
            .Equal(
                expected,
                list
                    .WithParameters(
                        ParameterReorder
                            .Apply(
                                list
                                    .Parameters,
                                Reversal(
                                    list
                                        .Parameters
                                        .Count)))
                    .ToFullString());
    }

    private static int[] Reversal(
        int count)
        => [
            ..Enumerable
                .Range(
                    0,
                    count)
                .Select(
                    index => count
                        - 1
                        - index)
        ];
}
