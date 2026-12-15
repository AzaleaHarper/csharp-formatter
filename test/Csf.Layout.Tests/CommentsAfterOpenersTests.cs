using Csf.Layout.Visitors;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A comment written after a token the visitors emit as text (a cast's parens, <c>(</c>,
/// <c>checked(</c>, a prefix operator, <c>?</c> and <c>:</c>, a chain's dot, <c>await</c>, the
/// opener of a switch expression, an initializer, a collection, a tuple or an interpolation
/// hole, a condition's <c>(</c>) stays where it was written (<see cref="CommentVisitor.TokenThen"/>).
/// Until 2026-12-15 the token's trailing trivia went with the token's text: dropped, the
/// comment failed the round-trip check and the whole file went unformatted (#384).
/// </summary>
public class CommentsAfterOpenersTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "after a cast's (",
        "var w = (/* c */ int)o;",
        "            = (/* c */ int)o;\n")]
    [InlineData(
        "after a cast's type",
        "var w = (int /* c */)o;",
        "            = (int /* c */)o;\n")]
    [InlineData(
        "after a nullable cast's type, before its )",
        "var w = (int? /* c */ )o;",
        "            = (int? /* c */)o;\n")]
    [InlineData(
        "after a cast's )",
        "var w = (int)/* c */ o;",
        "            = (int)/* c */ o;\n")]
    [InlineData(
        "after a parenthesized expression's (",
        "var w = (/* c */ o);",
        "            = (/* c */ o);\n")]
    [InlineData(
        "after checked's (",
        "var w = checked(/* c */ a);",
        "            = checked(/* c */ a);\n")]
    [InlineData(
        "after a unary minus",
        "var w = -/* c */ a;",
        "            = -/* c */ a;\n")]
    [InlineData(
        "after a negation",
        "var w = !/* c */ b;",
        "            = !/* c */ b;\n")]
    [InlineData(
        "after a ternary's ?",
        "var w = b ? /* c */ a : 1;",
        "                ? /* c */ a\n                : 1;\n")]
    [InlineData(
        "after a ternary's :",
        "var w = b ? a : /* c */ 1;",
        "                ? a\n                : /* c */ 1;\n")]
    [InlineData(
        "after a member access's dot",
        "var w = c./* c */ P;",
        "            = c\n                ./* c */ P;\n")]
    [InlineData(
        "after a conditional access's dot",
        "var w = c?./* c */ P;",
        "            = c\n                ?./* c */ P;\n")]
    [InlineData(
        "after a conditional access's ?",
        "var w = c?/* c */.P;",
        "            = c?/* c */ .P;\n")]
    [InlineData(
        "after a dot in a conditional access's tail",
        "var w = c?.F()./* c */ P;",
        "                ?.F()\n                ./* c */ P;\n")]
    [InlineData(
        "after a nested conditional access's dot",
        "var w = c?.F()?./* c */ P;",
        "                ?.F()\n                ?./* c */ P;\n")]
    [InlineData(
        "after a chain segment's dot",
        "var w = c.F()./* c */ P;",
        "                .F()\n                ./* c */ P;\n")]
    [InlineData(
        "after an inner chain segment's dot",
        "var w = c.F()./* c */ P.F();",
        "                .F()\n                ./* c */ P\n                .F();\n")]
    [InlineData(
        "after await",
        "var w = await /* c */ t;",
        "            = await /* c */ t;\n")]
    [InlineData(
        "after a switch expression's {",
        "var w = a switch { /* c */ 1 => 2, _ => 3 };",
        "            { /* c */\n                1 => 2,\n")]
    [InlineData(
        "after an empty switch expression's {",
        "var w = a switch { /* c */ };",
        "            { /* c */\n            };\n")]
    [InlineData(
        "after an array initializer's {",
        "var w = new[] { /* c */ 1, 2 };",
        "            { /* c */\n                1,\n                2,\n            };\n")]
    [InlineData(
        "after an empty initializer's {",
        "var w = new int[] { /* c */ };",
        "            = new int[] { /* c */ };\n")]
    [InlineData(
        "after an object initializer's {",
        "var w = new C { /* c */ P = 1 };",
        "            { /* c */\n                P = 1\n            };\n")]
    [InlineData(
        "after an interpolation hole's {",
        "var w = $\"{/* c */ a}\";",
        "            = $\"{/* c */ a}\";\n")]
    [InlineData(
        "after an interpolation hole's { with a format clause",
        "var w = $\"{/* c */ a:N2}\";",
        "            = $\"{/* c */ a:N2}\";\n")]
    [InlineData(
        "after a tuple's (",
        "var w = (/* c */ a, o);",
        "            = ( /* c */\n                a,\n                o);\n")]
    [InlineData(
        "after a collection expression's [",
        "int[] w = [/* c */ 1];",
        "        [ /* c */\n            1\n        ];\n")]
    [InlineData(
        "after an empty collection expression's [",
        "int[] w = [/* c */];",
        "            = [/* c */ ];\n")]
    [InlineData(
        "after an if's (",
        "if (/* c */ b) { }",
        "        if (/* c */ b)\n")]
    [InlineData(
        "after a while's (",
        "while (/* c */ b) { break; }",
        "        while (/* c */ b)\n")]
    [InlineData(
        "after a do-while's (",
        "do { } while (/* c */ b);",
        "        while (/* c */ b);\n")]
    [InlineData(
        "after a catch filter's (",
        "try { } catch (Exception) when (/* c */ b) { }",
        "        when (/* c */ b)\n")]
    public void A_Block_Comment_After_The_Token_Stays_Where_It_Was_Written(
        string because,
        string statement,
        string expected)
    {
        var output
            = Render(
                statement);

        Assert
            .True(
                output
                    .Contains(
                        expected,
                        StringComparison.Ordinal),
                $"{because}:\n{output}");

        Assert
            .Equal(
                1,
                output.Split("/* c */").Length - 1);
    }

    [Theory]
    [InlineData(
        "after a cast's )",
        "var w = (int)// c\n o;",
        "            = (int)// c\n                o;\n")]
    [InlineData(
        "after a unary minus",
        "var w = -// c\n a;",
        "            = -// c\n                a;\n")]
    [InlineData(
        "after a ternary's ?",
        "var w = b ? // c\n a : 1;",
        "                ? // c\n                    a\n                : 1;\n")]
    [InlineData(
        "after a member access's dot",
        "var w = c.// c\n P;",
        "            = c.// c\n                P;\n")]
    [InlineData(
        "after an if's (",
        "if (// c\n b) { }",
        "        if (// c\n            b)\n")]
    [InlineData(
        "after a switch expression's {",
        "var w = a switch { // c\n 1 => 2, _ => 3 };",
        "            { // c\n                1 => 2,\n")]
    [InlineData(
        "after a tuple's (",
        "var w = (// c\n a, o);",
        "            = ( // c\n                a,\n                o);\n")]
    public void A_Line_Comment_After_The_Token_Ends_Its_Line_And_The_Rest_Follows_Below(
        string because,
        string statement,
        string expected)
    {
        var output
            = Render(
                statement);

        Assert
            .True(
                output
                    .Contains(
                        expected,
                        StringComparison.Ordinal),
                $"{because}:\n{output}");

        Assert
            .Equal(
                1,
                output.Split("// c").Length - 1);
    }

    [Theory]
    [InlineData(
        "a cast",
        "var w = (int)o;",
        "            = (int)o;\n")]
    [InlineData(
        "a ternary",
        "var w = b ? a : 1;",
        "            = b\n                ? a\n                : 1;\n")]
    [InlineData(
        "a conditional access",
        "var w = c?.P;",
        "            = c\n                ?.P;\n")]
    [InlineData(
        "a chain",
        "var w = c.F().P;",
        "            = c\n                .F()\n                .P;\n")]
    [InlineData(
        "an if",
        "if (b) { }",
        "        if (b)\n")]
    [InlineData(
        "a tuple",
        "var w = (a, o);",
        "            = (\n                a,\n                o);\n")]
    public void Without_A_Comment_The_Layout_Is_Unchanged(
        string because,
        string statement,
        string expected)
    {
        var output
            = Render(
                statement);

        Assert
            .True(
                output
                    .Contains(
                        expected,
                        StringComparison.Ordinal),
                $"{because}:\n{output}");
    }

    private string Render(
        string statement)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        "using System;\n"
                            + "using System.Threading.Tasks;\n\n"
                            + "public class C\n{\n"
                            + "    public int P { get; set; }\n\n"
                            + "    public C F(int x = 0) => this;\n\n"
                            + "    public async Task M(object o, "
                            + "int a, bool b, C c, Task t)\n    {\n"
                            + $"        {statement}\n"
                            + "    }\n}\n"));
}
