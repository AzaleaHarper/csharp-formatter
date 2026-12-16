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

    // Roslyn writes `new delegate*<int, int> [2]`, `delegate*<int, int> *` and
    // `sizeof(delegate*<int, int> )`; a generic's `>` is glued to what follows it.
    [Theory]
    [InlineData("var table = new delegate*<int, int>[2];")]
    [InlineData("var typed = new delegate* managed<int, int>[3];")]
    [InlineData("var grid = new delegate* unmanaged<int, void>[2][];")]
    [InlineData("var filled = new delegate*<int, int>[] { null };")]
    [InlineData("var nested = new delegate*<int, int>*[2];")]
    [InlineData("var cast = (delegate*<int, int>*)null;")]
    [InlineData("var size = sizeof(delegate*<int, int>);")]
    [InlineData("var inner = new delegate*<delegate*<int, int>, delegate*<int, int>>[2];")]
    public void Keeps_A_Function_Pointer_Type_Glued_To_What_Follows_It(
        string statement)
        => Assert
            .Equal(
                statement,
                NormalizeStatement(
                    statement));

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

    // Roslyn ends the line after a lambda's attribute list as after a declaration's; a lambda
    // is an expression, so its attributes stay on its line.
    [Theory]
    [InlineData("var f = [Obsolete] static async Task<int> (int x) => x;")]
    [InlineData("var f = [A] [B] (int x) => x;")]
    [InlineData("Run([return: NotNull] (string s) => s);")]
    [InlineData("var f = [A] ([B] int x) => x;")]
    [InlineData("var t = flag ? [A] () => 1 : [B] () => 2;")]
    [InlineData("return [A] () => 1;")]
    [InlineData("Run(a, [A] () => 1);")]
    [InlineData("F(x => [A] () => x);")]
    public void Keeps_A_Lambdas_Attributes_On_Its_Line(
        string statement)
        => Assert
            .Equal(
                statement,
                SyntaxFactory
                    .ParseStatement(
                        statement)
                    .NormalizeSpacing()
                    .ToFullString());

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

    // Roslyn writes `(int? )x`; one repo holds about 750 of these.
    [Theory]
    [InlineData("var a = (int?)o;")]
    [InlineData("var a = (decimal?)(object)null;")]
    [InlineData("var t = typeof(int?);")]
    [InlineData("var d = default(int?);")]
    [InlineData("(int?, string?) pair = default;")]
    [InlineData("var p = ((int?, string?))o;")]
    [InlineData("F(typeof(int?), default(long?));")]
    [InlineData("Dictionary<int?, string?> map = null;")]
    public void Keeps_A_Nullable_Type_Glued_To_What_Closes_It(
        string statement)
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

    // Where Roslyn starts a line with no attribute lists there (an initializer's element, after
    // `{` and after each comma), the attributed lambda keeps that line; only the breaks the
    // lists made go. A comment keeps the line Roslyn gave it.
    [Theory]
    [InlineData(
        "var a = new Func<int>[] { [A] () => 1, [B] () => 2 };",
        "var a = new Func<int>[]\n{\n    [A] () => 1,\n    [B] () => 2\n};")]
    [InlineData(
        "var o = new Holder { Run = [A] () => 1 };",
        "var o = new Holder\n{\n    Run = [A] () => 1\n};")]
    [InlineData(
        "var s = x switch { 1 => [A] () => 1, _ => null };",
        "var s = x switch\n{\n    1 => [A] () => 1,\n    _ => null\n};")]
    [InlineData(
        "var f = [A] () => { return 1; };",
        "var f = [A] () =>\n{\n    return 1;\n};")]
    [InlineData(
        "var f = [A] // why\n () => 1;",
        "var f = [A] // why\n() => 1;")]
    public void Keeps_The_Lines_Roslyn_Starts_Without_A_Lambdas_Attributes(
        string statement,
        string expected)
        => Assert
            .Equal(
                expected,
                SyntaxFactory
                    .ParseStatement(
                        statement)
                    .NormalizeSpacing()
                    .ToFullString()
                    .Replace(
                        "\r\n",
                        "\n"));

    // The space after a nullable type stays where a word, an arrow or a conditional follows.
    [Theory]
    [InlineData("int? count = null;")]
    [InlineData("(int? Left, string? Right) pair = default;")]
    [InlineData("var r = x?[0];")]
    [InlineData("var s = o switch { int? => 1, _ => 2 };")]
    [InlineData("var c = o is int? ? 1 : 2;")]
    public void Keeps_The_Space_After_A_Nullable_Type_Before_A_Word(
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
    [InlineData("var a = (delegate*<int, int>)null;")]
    [InlineData("var a = new Func<int>[2];")]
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
}
