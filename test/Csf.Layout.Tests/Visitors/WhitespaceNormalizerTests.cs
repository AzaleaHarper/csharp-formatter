using System.Text.RegularExpressions;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class WhitespaceNormalizerTests
{
    [Fact]
    public void Csf_Layout_Normalizes_Only_Through_NormalizeSpacing()
    {
        var root
            = RepoRoot();

        Assert
            .NotNull(
                root);

        var offenders
            = Directory
                .EnumerateFiles(
                    Path
                        .Combine(
                            root,
                            "src",
                            "Csf.Layout"),
                    "*.cs",
                    SearchOption.AllDirectories)
                .Where(
                    static path =>
                        !path
                            .EndsWith(
                                "WhitespaceNormalizer.cs",
                                StringComparison.Ordinal))
                .SelectMany(
                    static path =>
                        File
                            .ReadLines(
                                path)
                            .Select(
                                (line, index) =>
                                    (
                                        Path: path,
                                        Line: index + 1,
                                        Text: line
                                            .Trim())))
                .Where(
                    static line =>
                        !line
                            .Text
                            .StartsWith(
                                "//",
                                StringComparison.Ordinal)
                        && line
                            .Text
                            .Contains(
                                ".NormalizeWhitespace(",
                                StringComparison.Ordinal))
                .Select(
                    static line => $"{Path.GetFileName(line.Path)}:{line.Line}")
                .ToList();

        Assert
            .Empty(
                offenders);
    }

    // Walks up from the test assembly looking for the repo's Csf.sln.
    private static string? RepoRoot()
    {
        var directory
            = Path
                .GetDirectoryName(
                    typeof(WhitespaceNormalizerTests)
                        .Assembly
                        .Location);

        while (directory is not null
            && !File
                .Exists(
                    Path
                        .Combine(
                            directory,
                            "Csf.sln")))
        {
            directory
                = Path
                    .GetDirectoryName(
                        directory);
        }

        return directory;
    }

    [Fact]
    public void Keeps_A_Comment_Before_An_Omitted_Size()
    {
        // The omitted-size rule removes only whitespace after the comma.
        var normalized
            = SyntaxFactory
                .ParseStatement(
                    "int[, /* rank */] a = null;")
                .NormalizeSpacing()
                .ToFullString();

        Assert
            .Matches(
                @"\[,\s*/\* rank \*/\s*\]",
                normalized);
    }

    [Theory]
    [InlineData("foreach (var (a, b) in xs) { }")]
    [InlineData("foreach ((int a, int b) in xs) { }")]
    [InlineData("try { } catch (Exception) when (F()) { }")]
    public void Keeps_A_Keyword_Apart_After_A_Statement_Header(
        string statement)
        => Assert
            .Equal(
                statement,
                NormalizeStatement(
                    statement));

    // Roslyn lays initializers, switch expressions and queries over several lines; the
    // spacing between tokens is what these tests check, so line breaks and indentation
    // collapse to one space (that cannot separate two glued tokens).
    private static string NormalizeStatement(
        string statement)
        => Regex
            .Replace(
                SyntaxFactory
                    .ParseStatement(
                        statement)
                    .NormalizeSpacing()
                    .ToFullString(),
                @"\s+",
                " ")
            .Trim();

    [Theory]
    [InlineData("object?[] items = null;")]
    [InlineData("int?[]? counts = null;")]
    [InlineData("var grid = new string?[2][];")]
    [InlineData("List<int?[]> rows = null;")]
    public void Keeps_A_Nullable_Element_Type_Glued_To_Its_Rank(
        string statement)
        // Roslyn writes `object? []`; csf rendered it so 1,100 times in one repo.
        => Assert
            .Equal(
                statement,
                NormalizeStatement(
                    statement));

    // Roslyn's NormalizeWhitespace glues each of these (`B()is null`, `var(a, b)`, ...).
    [Theory]
    [InlineData("var a = B() is null;")]
    [InlineData("var a = typeof(C) is null;")]
    [InlineData("var a = default(int) is 0;")]
    [InlineData("var a = (B(), 1) is (null, 1);")]
    [InlineData("var a = (B()) is null;")]
    [InlineData("var a = s! is null;")]
    [InlineData("var a = n++ is 1;")]
    [InlineData("var a = Make() with { X = 1 };")]
    [InlineData("var a = s! with { X = 1 };")]
    [InlineData("var a = o switch { { } when F() => 1, (1, 2) when F() => 2, _ => 3 };")]
    [InlineData("var (a, b) = T();")]
    [InlineData("var a = o is var (b, c);")]
    [InlineData("return [1, 2];")]
    [InlineData("var q = from v in xs where F(v) select F(v);")]
    [InlineData("var q = from v in xs orderby F(v) ascending, F(v) descending select v;")]
    [InlineData("var q = from v in xs join w in xs on F(v) equals F(w) into g select g;")]
    public void Keeps_A_Word_Apart_From_The_Token_Before_It(
        string statement)
        => Assert
            .Equal(
                statement,
                NormalizeStatement(
                    statement));

    [Theory]
    [InlineData("var first = xs?[0];")]
    [InlineData("int[] picked = flag ? [1, 2] : [];")]
    public void Leaves_A_Question_Mark_Before_A_Bracket_Alone_Outside_A_Type(
        string statement)
        // A null-conditional element access stays glued; a conditional's collection
        // keeps its space.
        => Assert
            .Equal(
                statement,
                NormalizeStatement(
                    statement));

    // What Roslyn already spaces or glues correctly stays as it was.
    [Theory]
    [InlineData("var a = (int)B();")]
    [InlineData("var a = (object)null;")]
    [InlineData("var a = new[] { 1 };")]
    [InlineData("var a = this[0];")]
    [InlineData("var a = B()?.ToString();")]
    [InlineData("var a = !b;")]
    [InlineData("var a = ++n;")]
    [InlineData("int[] a = [..xs, 1];")]
    [InlineData("var a = $\"{x}text\";")]
    [InlineData("var a = ((a, b), c);")]
    [InlineData("int[,] a = null;")]
    [InlineData("int[,,] a = null;")]
    [InlineData("var a = typeof(Dictionary<,>);")]
    [InlineData("var a = typeof(Func<,,>);")]
    [InlineData(
        "int[, ] a = null;",
        "int[,] a = null;")]
    public void Leaves_Correct_Spacing_Alone(
        string statement,
        string? expected = null)
        => Assert
            .Equal(
                expected ?? statement,
                NormalizeStatement(
                    statement));
}
