using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A chopped chain link's indent is text in the file's indent unit (<see
/// cref="SemanticContext.IndentUnit"/>), so it follows <c>indent_style</c> and
/// <c>indent_size</c> as the renderer's own indentation does. Audit L2, 2026-12-13: under
/// tabs the links got tabs plus four spaces, and under a size of two they went four in.
/// </summary>
public class ChainIndentUnitTests
{
    private const string Source
        = """
          class C
          {
              int M(List<int> items)
              {
                  return items.Where(item => item > 0).Select(item => item * 2).Count();
              }
          }
          """;

    [Fact]
    public void The_Last_Line_Probe_Counts_A_Tab_Prefix_As_One_Level()
    {
        using var scope
            = SemanticContext
                .Enter(
                    indentUnit: "\t",
                    model: null);

        Assert
            .Equal(
                1,
                DocShape
                    .LastLineIndent(
                        new DocConcat(
                            [
                                new DocText(
                                    "a"),
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "\t"),
                                new DocText(
                                    "?.b"),
                            ])));
    }

    [Fact]
    public void The_Last_Line_Probe_Counts_A_Two_Space_Prefix_As_One_Level_Under_That_Unit()
    {
        using var scope
            = SemanticContext
                .Enter(
                    indentUnit: "  ",
                    model: null);

        Assert
            .Equal(
                1,
                DocShape
                    .LastLineIndent(
                        new DocConcat(
                            [
                                new DocText(
                                    "a"),
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "  "),
                                new DocText(
                                    ".b"),
                            ])));
    }

    [Fact]
    public void Under_A_Size_Of_Two_A_Link_Is_Two_Spaces_Past_Its_Receiver()
    {
        var lines
            = Render(
                IndentStyle.Space,
                "  ",
                2)
                .Split(
                    '\n');

        Assert
            .Contains(
                "    return items",
                lines);

        Assert
            .Contains(
                "      .Where(",
                lines);

        Assert
            .Contains(
                "        item => item > 0)",
                lines);
    }

    [Fact]
    public void Under_Tabs_Every_Line_Is_Indented_With_Tabs_Only()
    {
        var lines
            = Render(
                IndentStyle.Tab,
                "\t",
                4)
                .Split(
                    '\n');

        Assert
            .All(
                lines,
                line =>
                    Assert
                        .DoesNotContain(
                            " ",
                            LeadingWhitespace(
                                line)));

        Assert
            .Contains(
                "\t\t\t.Where(",
                lines);

        Assert
            .Contains(
                "\t\t\t\titem => item > 0)",
                lines);
    }

    private static string Render(
        IndentStyle indentStyle,
        string indentUnit,
        int indentWidth,
        string source = Source)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var doc
            = CSharpDocBuilder
                .Build(
                    compilationUnitSyntax,
                    indentUnit: indentUnit,
                    model: null,
                    newlinesInInterpolationsAllowed: true,
                    separateImportDirectiveGroups: false);

        return new DocRenderer(
            indentStyle: indentStyle,
            indentWidth: indentWidth)
            .Render(
                doc);
    }

    private static string LeadingWhitespace(
        string line)
        => line[..(line.Length - line.TrimStart().Length)];
}
