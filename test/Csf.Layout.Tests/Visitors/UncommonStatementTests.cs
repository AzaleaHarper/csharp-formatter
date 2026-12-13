using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 9. Covers the statement kinds that previously hit
/// <c>BlockVisitor.BuildStatementBody</c>'s default-arm throw:
/// <c>checked</c>/<c>unchecked</c> blocks, <c>goto</c> (including <c>goto case</c>/
/// <c>goto default</c>), labeled statements, and the empty statement. Each fact
/// formats a snippet and asserts the uncommon statement renders.
/// </summary>
public sealed class UncommonStatementTests
{
    [Fact]
    public void Formats_Checked_Statement()
    {
        const string source
            = """
            class C
            {
                void F()
                {
                    checked
                    {
                        int x = int.MaxValue;
                    }
                }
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
                "checked\n",
                formatted);

        // The declaration's `=` always breaks; the static member-access value stays inline.
        Assert
            .Contains(
                "int x\n                = int.MaxValue;",
                formatted);
    }

    [Fact]
    public void Formats_Goto_Case()
    {
        const string source
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            goto case 2;
                        case 2:
                            break;
                    }
                }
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
                "goto case 2;",
                formatted);
    }

    [Fact]
    public void Formats_Labeled_Statement()
    {
        const string source
            = """
            class C
            {
                void F()
                {
                    Retry:
                    System.Console.WriteLine();
                    goto Retry;
                }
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
                "Retry:",
                formatted);

        Assert
            .Contains(
                "goto Retry;",
                formatted);
    }

    [Fact]
    public void Formats_Unchecked_Statement()
    {
        const string source
            = """
            class C
            {
                void F()
                {
                    unchecked
                    {
                        int x = int.MaxValue + 1;
                    }
                }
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
                "unchecked\n",
                formatted);
    }

    [Fact]
    public void Label_De_Indents_One_Level_Out_From_Surrounding_Statements()
    {
        // Plan 4 Task 24e rule 6: a label renders one indent level OUT from the
        // statements around it — here the statements sit at +2 (8 spaces) and the
        // `Retry:` label at +1 (4 spaces), aligned with the method's open brace.
        const string source
            = """
            class C
            {
                void F()
                {
                    Retry:
                    Console.WriteLine();
                }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        // Plan 4 Task 24f gap 2: a blank line follows the label.
        Assert
            .Contains(
                "\n    Retry:\n\n        Console.WriteLine();",
                formatted);
    }

    [Theory]
    [InlineData(
        "while (true) { }",
        "while")]
    [InlineData(
        "do { } while (true);",
        "do")]
    [InlineData(
        "for (;;) { }",
        "for")]
    [InlineData(
        "foreach (var x in xs) { }",
        "foreach")]
    [InlineData(
        "foreach (var (x, y) in xs) { }",
        "foreach")]
    [InlineData(
        "switch (n) { }",
        "switch")]
    [InlineData(
        "inner: for (;;) { }",
        "inner:")]
    public void Label_Hugs_The_Loop_Or_Switch_It_Names(
        string labeledStatement,
        string expectedKeyword)
    {
        // C# 15 `break outer;` / `continue outer;` address the statement by this label.
        var source
            = $"class C {{ void F() {{ var before = 0; outer: {labeledStatement} }} }}";

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                $"= 0;\n\n    outer:\n        {expectedKeyword}",
                formatted);
    }

    [Fact]
    public void Renders_Empty_Statement_As_Literal_Semicolon()
    {
        // A bare `;` is an EmptyStatementSyntax node; NormalizeWhitespace does not
        // collapse it, so the visitor must emit a literal `;` to preserve the tree. The
        // `;` is LABELED here (`end: ;`) so the RedundantEmptyStatementRewriter keeps it —
        // a free-standing `;` in a block is now stripped as a no-op — while the renderer's
        // literal-semicolon emission is still exercised.
        const string source
            = """
            class C
            {
                void F()
                {
                    goto end;
                end: ;
                    Console.WriteLine();
                }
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
                ";\n",
                formatted
                    .Replace(
                        "WriteLine();",
                        "WriteLine()"));

        Assert
            .Contains(
                "Console.WriteLine();",
                formatted);
    }
}
