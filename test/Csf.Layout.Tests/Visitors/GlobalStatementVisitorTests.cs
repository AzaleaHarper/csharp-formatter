using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 6. A <c>Program.cs</c> entry point uses top-level statements — Roslyn
/// models each as a <c>GlobalStatementSyntax</c> member of the compilation unit.
/// <c>CSharpDocBuilder</c> previously threw on that member kind. Each fact formats a
/// top-level-statements snippet and asserts the statements render at column 0.
/// </summary>
public sealed class GlobalStatementVisitorTests
{
    [Fact]
    public void A_Top_Level_Local_Whose_Name_Went_Below_Its_Type_Is_Followed_By_A_Blank_Line()
    {
        // The `=` goes with the name (her ruling 2026-12-13); the local still reads as
        // multi-line, so the blank line after it stays.
        Assert
            .Equal(
                "OrchardHarvestPredictionCompositeContainer\n    expectedOrchardHarvestPredictionCompositeContainer\n        = Create();\n\ncount++;\n",
                new DocRenderer()
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                "OrchardHarvestPredictionCompositeContainer expectedOrchardHarvestPredictionCompositeContainer = Create();\ncount++;")));
    }

    [Fact]
    public void Formats_Single_Top_Level_Statement()
    {
        // A single-identifier invocation has no member-access callee, so the
        // formatter keeps it on one line — see PR notes on the multi-member-access
        // argument-wrapping quirk (out of Task 6 scope).
        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            "Run();"));

        Assert
            .Equal(
                "Run();\n",
                formatted);
    }

    [Fact]
    public void Formats_Top_Level_Statements_Followed_By_A_Type()
    {
        const string source
            = """
            var greeter = new Greeter();
            greeter.Greet();

            class Greeter
            {
                public void Greet() { }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "var greeter\n    = new Greeter();",
                formatted);

        Assert
            .Contains(
                "internal class Greeter",
                formatted);
    }

    [Fact]
    public void Renders_A_Leading_Comment_On_A_Top_Level_Statement_Exactly_Once()
    {
        // Regression: a GlobalStatementSyntax and its inner StatementSyntax share the
        // same first token, so emitting CommentVisitor.BuildLeading for both walked the
        // leading trivia twice and duplicated the comment line.
        const string source
            = """
            // greet the world
            Run();
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        var commentCount
            = formatted.Split("// greet the world").Length - 1;

        Assert
            .Equal(
                1,
                commentCount);
    }

    [Fact]
    public void Renders_Top_Level_Statements_At_Column_Zero()
    {
        const string source
            = """
            int total = 0;
            total++;
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        // The declaration's `=` breaks, making it multi-line — which earns a trailing
        // blank line before the next statement.
        Assert
            .Equal(
                "int total\n    = 0;\n\ntotal++;\n",
                formatted);
    }
}
