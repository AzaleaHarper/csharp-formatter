using Csf.Layout.Visitors;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A comment between an operator or keyword and the value after it (<c>= // why</c>,
/// <c>return /* why */ 1</c>, an own-line comment between <c>=</c> and the value) stays where
/// it was written (<see cref="CommentVisitor.OperatorThen"/>). Until 2026-12-13 it was in
/// neither the operator's layout nor the value's: dropped, it failed the round-trip check
/// and the whole file went unformatted.
/// </summary>
public class CommentsAfterOperatorsTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "a line comment after a field's =",
        "private int field = // why\n 42;",
        "    private int field\n        = // why\n            42;\n")]
    [InlineData(
        "a block comment after a field's =",
        "private int other = /* block */ 7;",
        "    private int other\n        = /* block */ 7;\n")]
    [InlineData(
        "an own-line comment between a field's = and its value",
        "private int field =\n // why\n 42;",
        "    private int field\n        =\n            // why\n            42;\n")]
    [InlineData(
        "a line comment after a local's =",
        "void M() { var local = // why\n 1; }",
        "        var local\n            = // why\n                1;\n")]
    [InlineData(
        "a block comment after a local's =",
        "void M() { int typed = /* inline */ 5; }",
        "        int typed\n            = /* inline */ 5;\n")]
    [InlineData(
        "a line comment after an assignment's =",
        "void M(int value) { value = // why\n 2; }",
        "        value\n            = // why\n                2;\n")]
    [InlineData(
        "a line comment after a compound assignment's operator",
        "void M(int value) { value += // why\n 2; }",
        "        value\n            += // why\n                2;\n")]
    [InlineData(
        "a line comment after an initializer member's =",
        "object M() { return new System.UriBuilder { Port = // why\n 80 }; }",
        "            Port = // why\n                80,\n")]
    [InlineData(
        "a line comment after a property's =>",
        "public int P => // why\n 3;",
        "    public int P\n        => // why\n            3;\n")]
    [InlineData(
        "a line comment after a method's =>",
        "public int M() => // why\n 3;",
        "    public int M()\n        => // why\n            3;\n")]
    [InlineData(
        "a line comment after return",
        "int M() { return // why\n 1; }",
        "        return // why\n            1;\n")]
    [InlineData(
        "a block comment after return",
        "int M() { return /* why */ 1; }",
        "        return /* why */ 1;\n")]
    [InlineData(
        "a line comment before a collection value, which opens its own line",
        "void M() { int[] values = // why\n [1, 2]; }",
        "        int[] values\n            = // why\n            [\n                1,\n                2,\n            ];\n")]
    [InlineData(
        "an own-line comment before a collection value",
        "void M() { int[] values =\n // why\n [1, 2]; }",
        "        int[] values\n            =\n            // why\n            [\n                1,\n                2,\n            ];\n")]
    [InlineData(
        "a line comment before an assigned collection",
        "void M(int[] values) { values = // why\n [1, 2]; }",
        "        values\n            = // why\n            [\n                1,\n                2,\n            ];\n")]
    [InlineData(
        "a line comment after throw",
        "void M() { throw // why\n new System.Exception(); }",
        "        throw // why\n            new System.Exception();\n")]
    public void Keeps_The_Comment_Where_It_Was_Written(
        string because,
        string member,
        string expected)
    {
        var output
            = Render(
                $"public class C\n{{\n    {member}\n}}\n");

        Assert.True(
            output
                .Contains(
                    expected,
                    StringComparison.Ordinal),
            $"{because}:\n{output}");

        var comment
            = member
                .Contains(
                    "/* block */",
                    StringComparison.Ordinal)
            ? "/* block */"
            : member
                .Contains(
                    "/* inline */",
                    StringComparison.Ordinal)
                ? "/* inline */"
                : member
                    .Contains(
                        "/* why */",
                        StringComparison.Ordinal)
                    ? "/* why */"
                    : "// why";

        Assert.Equal(
            1,
            output
                .Split(
                    comment)
                .Length
                - 1);
    }

    [Theory]
    [InlineData(
        "a field",
        "private int field = 42;",
        "    private int field\n        = 42;\n")]
    [InlineData(
        "a return",
        "int M() { return 1; }",
        "        return 1;\n")]
    [InlineData(
        "a property's =>",
        "public int P => 3;",
        "    public int P\n        => 3;\n")]
    public void Without_A_Comment_The_Layout_Is_Unchanged(
        string because,
        string member,
        string expected)
    {
        var output
            = Render(
                $"public class C\n{{\n    {member}\n}}\n");

        Assert.True(
            output
                .Contains(
                    expected,
                    StringComparison.Ordinal),
            $"{because}:\n{output}");
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
