using System.Text.RegularExpressions;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// The same-line comment after an expression's last token is printed exactly once: by the
/// list that lays the expression out as an item (after its separator), or else by the
/// expression's own layout (<see cref="CommentVisitor.OwnsTrailingComment"/>). A wrapped
/// binary printed it as well as the list around it, twice, and a chain, an identifier, a
/// call and every other expression printed it nowhere when no list did: either way the
/// round-trip check refused the file.
/// </summary>
public sealed class TrailingCommentOwnershipTests
{
    private const string Members
        = """
            int first, second, y;
            int[] values = new int[9];
            string text = "";
            (int, int)[] pairs = [];
            int P { get; set; }
            static int F(int a, int b) => a;
            static int G(System.Func<int> f, int b) => b;

        """;

    [Fact]
    public void A_Comment_Before_The_Semicolon_Moves_It_One_Level_In()
    {
        var formatted
            = Format(
                "int M() { return y // note\n; }");

        Assert
            .Matches(
                "\n {8}return y // note\n {12};\n",
                formatted);
    }

    [Fact]
    public void A_Condition_Comment_Moves_The_Parenthesis_One_Level_In()
    {
        var formatted
            = Format(
                "void M() { while (text.Trim().Contains(\"a\") // note\n) { } }");

        Assert
            .Matches(
                "\n {8}while \\(text\n {12}\\.Trim\\(\\)\n {12}\\.Contains\\(\n {16}\"a\"\\) // note\n {12}\\)\n",
                formatted);
    }

    [Fact]
    public void A_Condition_Operand_Keeps_Its_Comment_With_No_Blank_Line_After()
    {
        var formatted
            = Format(
                "void M() { if (first + second.GetHashCode().GetHashCode() > 0 // note\n && y > 0) { } }");

        Assert
            .Matches(
                "> 0 // note\n {12}&& y > 0\\)",
                formatted);
    }

    [Fact]
    public void A_Declaration_And_An_Assignment_End_Alike()
    {
        var formatted
            = Format(
                "void M() { var x = 1 // note\n; y = 1 // note\n; }");

        Assert
            .Matches(
                "\n {8}var x\n {12}= 1 // note\n {16};\n",
                formatted);

        Assert
            .Matches(
                "\n {8}y\n {12}= 1 // note\n {16};\n",
                formatted);
    }

    [Fact]
    public void A_Wrapped_Argument_Puts_Its_Comment_After_The_Comma()
    {
        var formatted
            = Format(
                "void M() { F(first + second.GetHashCode().GetHashCode() // note\n, y); }");

        Assert
            .Matches(
                @"\.GetHashCode\(\), // note\n {12}y\);",
                formatted);
    }

    [Fact]
    public void An_Enum_Member_Comment_Follows_Its_Comma()
    {
        var formatted
            = Format(
                "enum E { A = 1 // note\n, B = 2, }");

        Assert
            .Matches(
                "\n {8}A = 1, // note\n {8}B = 2,\n",
                formatted);
    }

    // EnumVisitor prints a member's comment after its comma and lays the value out as text,
    // so no layout asks who owns it today; the answer is pinned here for when one does.
    [Theory]
    [InlineData(
        "an enum member's value, which the member list prints",
        "enum E { A = 1 // note\n, B }",
        false)]
    [InlineData(
        "the same value as a method's body, which prints its own",
        "class C { int M() => 1 // note\n; }",
        true)]
    public void An_Enum_Member_List_Owns_Its_Values_Comments(
        string because,
        string source,
        bool owns)
    {
        _
            = because;

        var value
            = CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot()
                .DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .First();

        Assert
            .Equal(
                owns,
                CommentVisitor
                    .OwnsTrailingComment(
                        value));
    }

    [Theory]
    [InlineData(
        "an operand of a binary",
        "void M() { var x = first * second.GetHashCode().GetHashCode() // note\n + 1; }")]
    [InlineData(
        "an argument",
        "void M() { F(first + second.GetHashCode() // note\n, y); }")]
    [InlineData(
        "the last argument",
        "void M() { F(y, first + second // note\n); }")]
    [InlineData(
        "a named argument",
        "void M() { F(b: y, a: first + second // note\n); }")]
    [InlineData(
        "a constructor argument",
        "void M() { var x = new System.Collections.Generic.List<int>(first + second // note\n); }")]
    [InlineData(
        "a lambda argument's body",
        "void M() { G(() => text.Trim().Length // note\n, y); }")]
    [InlineData(
        "an array element",
        "void M() { var x = new[] { first + second // note\n, y }; }")]
    [InlineData(
        "a collection element",
        "void M() { int[] x = [first + second // note\n, y]; }")]
    [InlineData(
        "an object initializer value",
        "void M() { var c = new C { P = first + second // note\n, y = 1 }; }")]
    [InlineData(
        "a switch arm's result",
        "int M() => y switch { 1 => first + second // note\n, _ => 0 };")]
    [InlineData(
        "a switch arm's plain result",
        "int M() => y switch { 1 => first // note\n, _ => 0 };")]
    [InlineData(
        "a switch arm's chained result",
        "int M() => y switch { 1 => text.Trim().Length // note\n, _ => 0 };")]
    [InlineData(
        "a ternary's condition",
        "int M() => first + second // note\n > 0 ? 1 : 2;")]
    [InlineData(
        "a ternary's first branch",
        "int M() => y > 0 ? first + second // note\n : 2;")]
    [InlineData(
        "a ternary's last branch, as an argument",
        "void M() { F(y > 0 ? 1 : first + second // note\n, y); }")]
    [InlineData(
        "a ternary's last branch, returned",
        "int M() { return y > 0 ? 1 : text.Trim().Length // note\n; }")]
    [InlineData(
        "attribute arguments",
        "[System.Obsolete(\"first\" + \"second\" // note\n, false)] void M() { }")]
    [InlineData(
        "one attribute argument",
        "[System.Obsolete(\"first\" // note\n)] void M() { }")]
    [InlineData(
        "a returned identifier",
        "int M() { return y // note\n; }")]
    [InlineData(
        "a returned chain",
        "int M() { return text.Trim().Length // note\n; }")]
    [InlineData(
        "a yielded chain",
        "System.Collections.Generic.IEnumerable<int> M() { yield return text.Trim().Length // note\n; }")]
    [InlineData(
        "a declaration's value",
        "void M() { var x = text.Length // note\n; }")]
    [InlineData(
        "an assignment's value",
        "void M() { y = 1 // note\n; }")]
    [InlineData(
        "a nested assignment's atom",
        "void M() { first = second = 1 // note\n; }")]
    [InlineData(
        "a nested assignment's value",
        "void M() { first = second = text.Trim().Length // note\n; }")]
    [InlineData(
        "a call statement",
        "void M() { F(y, y) // note\n; }")]
    [InlineData(
        "a field's value",
        "int z = 1 // note\n;")]
    [InlineData(
        "a property's initializer",
        "int Q { get; set; } = 1 // note\n;")]
    [InlineData(
        "a method's short body",
        "int M() => y // note\n;")]
    [InlineData(
        "an expression body's switch expression",
        "int M() => y switch { _ => 0 } // note\n;")]
    [InlineData(
        "an expression-bodied property",
        "int R => text.Length // note\n;")]
    [InlineData(
        "an accessor's body",
        "int S { get => text.Trim().Length // note\n; }")]
    [InlineData(
        "a local function's body",
        "void M() { int L() => text.Trim().Length // note\n; }")]
    [InlineData(
        "a lambda's body in a declaration",
        "void M() { System.Func<int> f = () => text.Trim().Length // note\n; }")]
    [InlineData(
        "a for condition",
        "void M() { for (var i = 0; i < first + second // note\n; i++) { } }")]
    [InlineData(
        "a for incrementor",
        "void M() { for (var i = 0; i < 9; i += text.Trim().Length // note\n) { } }")]
    [InlineData(
        "an if condition",
        "void M() { if (text.Trim().Contains(\"a\") // note\n) { } }")]
    [InlineData(
        "a condition's first operand",
        "void M() { if (text.Trim().Contains(\"a\") // note\n && y > 0) { } }")]
    [InlineData(
        "a condition's last operand",
        "void M() { if (y > 0 && first + second > 0 // note\n) { } }")]
    [InlineData(
        "a negated chain's last operand",
        "void M() { if (!(y > 0 && text.Trim().Contains(\"a\") // note\n)) { } }")]
    [InlineData(
        "a negated chain",
        "void M() { if (!(y > 0 && y < 9) // note\n) { } }")]
    [InlineData(
        "a parenthesized chain's last operand",
        "void M() { if ((y > 0 && text.Trim().Contains(\"a\") // note\n)) { } }")]
    [InlineData(
        "a parenthesized sub-group operand",
        "void M() { if ((y > 0 || y < 9) // note\n && y > 0) { } }")]
    [InlineData(
        "a pattern condition",
        "void M() { if (text is { Length: > 0 } // note\n) { } }")]
    [InlineData(
        "a while condition",
        "void M() { while (text.Trim().Contains(\"a\") // note\n) { } }")]
    [InlineData(
        "a do-while condition",
        "void M() { do { } while (text.Trim().Contains(\"a\") // note\n); }")]
    [InlineData(
        "a catch filter",
        "void M() { try { } catch (System.Exception e) when (e.Message.Trim().Contains(\"a\") // note\n) { } }")]
    [InlineData(
        "a foreach collection",
        "void M() { foreach (var c in text // note\n) { } }")]
    [InlineData(
        "a chained foreach collection",
        "void M() { foreach (var c in text.Trim().Trim() // note\n) { } }")]
    [InlineData(
        "a deconstructing foreach collection",
        "void M() { foreach (var (a, b) in pairs // note\n) { } }")]
    [InlineData(
        "a using resource",
        "void M() { using (var r = new System.IO.StringReader(text) // note\n) { } }")]
    [InlineData(
        "a lock expression",
        "void M() { lock (text // note\n) { } }")]
    [InlineData(
        "a fixed declaration",
        "unsafe void M() { fixed (char* c = text // note\n) { } }")]
    [InlineData(
        "a switch statement's expression",
        "void M() { switch (text.Length // note\n) { case 1: break; } }")]
    [InlineData(
        "a case guard",
        "void M() { switch (y) { case int v when v > 0 // note\n: break; } }")]
    [InlineData(
        "an enum member's value",
        "enum E { A = 1 // note\n, B = 2, }")]
    [InlineData(
        "the last enum member's value",
        "enum E { A = 1, B = 2 // note\n, }")]
    [InlineData(
        "a using resource",
        "void M() { using (text // note\n) { } }")]
    [InlineData(
        "an anonymous type's value atom",
        "void M() { var t = new { Q = y // note\n, R = 1 }; }")]
    [InlineData(
        "a switch arm's guard",
        "int M() => y switch { int v when v > 0 // note\n => 1, _ => 0 };")]
    [InlineData(
        "a switch arm's simple guard",
        "int M(bool b) => y switch { _ when b // note\n => 1, _ => 0 };")]
    [InlineData(
        "a for loop's counter",
        "void M() { for (var i = 0 // note\n; i < 9; i++) { } }")]
    [InlineData(
        "a for loop's declarations",
        "void M() { for (int i = 0, j = 1 // note\n; i < 9; i++) { } }")]
    [InlineData(
        "a for loop's initializers",
        "void M() { int i, j; for (i = 0, j = 1 // note\n; i < 9; i++) { } }")]
    [InlineData(
        "a for loop's incrementors",
        "void M() { for (var i = 0; i < 9; i++, y++ // note\n) { } }")]
    [InlineData(
        "a conditional access",
        "int? M() { return text?.Trim().Length // note\n; }")]
    [InlineData(
        "an await",
        "async System.Threading.Tasks.Task<int> M() { return await System.Threading.Tasks.Task.FromResult(1) // note\n; }")]
    [InlineData(
        "a cast",
        "int M() { return (int)y // note\n; }")]
    [InlineData(
        "an element access",
        "int M() { return values[0] // note\n; }")]
    [InlineData(
        "a thrown object",
        "void M() { throw new System.Exception(text) // note\n; }")]
    [InlineData(
        "a collection block",
        "void M() { int[] x = [1, 2] // note\n; }")]
    [InlineData(
        "an object creation with an initializer",
        "void M() { var b = new System.Text.StringBuilder { Capacity = 1 } // note\n; }")]
    [InlineData(
        "a returned switch expression",
        "int M() { return y switch { _ => 0 } // note\n; }")]
    [InlineData(
        "a tuple element",
        "void M() { var t = (text.Trim().Length // note\n, y); }")]
    [InlineData(
        "an anonymous type's member",
        "void M() { var t = new { Q = text.Trim().Length // note\n, R = 1 }; }")]
    [InlineData(
        "an indexer argument",
        "void M() { var t = values[text.Trim().Length // note\n]; }")]
    [InlineData(
        "a parenthesized operand",
        "void M() { var t = (text.Trim().Length // note\n) + 1; }")]
    [InlineData(
        "an is-type check",
        "bool M() { return text is string // note\n; }")]
    [InlineData(
        "an assignment's collection",
        "void M() { values = [1, 2] // note\n; }")]
    [InlineData(
        "a parenthesized chain",
        "void M() { if ((y > 0 && y < 9) // note\n) { } }")]
    [InlineData(
        "an is-check's operand",
        "bool M() { return text // note\n is string; }")]
    [InlineData(
        "an as-cast's operand",
        "object M() { return text.Trim() // note\n as object; }")]
    [InlineData(
        "a block comment",
        "int M() { return text.Trim().Length /* note */; }")]
    [InlineData(
        "two comments",
        "int M() { return text.Trim().Length /* one */ // two\n; }")]
    public void Comment_After_The_Last_Token_Is_Printed_Once(
        string because,
        string member)
    {
        _
            = because;

        _
            = RoundTripRendering
                .RenderKeepingEveryTokenAndComment(
                    $"class C\n{{\n{Members}    {member}\n}}\n");
    }

    [Fact]
    public void One_Attribute_Argument_Keeps_Its_Comment_Before_The_Parenthesis()
    {
        var formatted
            = Format(
                "[System.Obsolete(\"first\" // note\n)] void M() { }");

        Assert
            .Matches(
                "\\[System\\.Obsolete\\(\"first\" // note\n {8}\\)\\]",
                formatted);
    }

    private static string Format(
        string member)
        => RoundTripRendering
            .RenderKeepingEveryTokenAndComment(
                $"class C\n{{\n{Members}    {member}\n}}\n");

    [Fact]
    public void The_Last_Enum_Member_Keeps_Its_Comment_After_The_Added_Comma()
    {
        // csf ends every member with a comma, so the source's tokens are not kept here: the
        // comment is asserted directly.
        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            "enum E { A = 1, B = 2 // note\n }"))
                .Replace(
                    "\r\n",
                    "\n");

        Assert
            .Matches(
                "\n {4}B = 2, // note\n[}]",
                formatted);

        Assert
            .Single(
                Regex
                    .Matches(
                        formatted,
                        "// note"));
    }
}
