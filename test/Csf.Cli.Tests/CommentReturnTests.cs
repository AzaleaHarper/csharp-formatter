using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Where <see cref="CommentReturn"/> writes a comment the layout lost, given a stand-in layout
/// that writes the tokens in a fixed way and no comment at all. The golden cases show the same
/// with csf's own layout.
/// </summary>
public sealed class CommentReturnTests
{
    [Fact]
    public void A_Comment_Written_Twice_Is_Written_Once()
        => Assert.Equal(
            "a /* c */ + b;\n",
            CommentReturn.LayOut(
                "/* c */ a /* c */ + b;\n",
                root => root
                    .ToFullString()
                    .Contains(
                        "/* c */",
                        StringComparison.Ordinal)
                    ? "/* c */ a /* c */ + b;\n"
                    : "a + b;\n",
                null,
                Parse("a /* c */ + b;")));

    // A directive a token too far on, or indented, is back between its tokens at column 0.
    [Theory]
    [InlineData("f(a)\n#region r\n;\nb;\n#endregion\n")]
    [InlineData("f(a\n    #region r\n);\nb;\n#endregion\n")]
    public void A_Directive_Laid_Out_In_Another_Place_Goes_Back(
        string firstLayout)
    {
        var root
            = Parse("f(a\n#region r\n    );\nb;\n#endregion\n");

        Assert.Equal(
            "f(a\n#region r\n    );\nb;\n#endregion\n",
            CommentReturn.LayOut(
                firstLayout,
                hidden => hidden
                    .ToFullString()
                    .Contains(
                        "#region",
                        StringComparison.Ordinal)
                    ? firstLayout
                    : "f(a);\nb;\n",
                null,
                root));
    }

    // The controls: a layout that loses code is not mended, so the file is refused as before.
    [Theory]
    [InlineData("a;\n")]
    [InlineData("a + b + b;\n")]
    [InlineData("b + a;\n")]
    [InlineData("a + ;\n")]
    public void A_Layout_That_Changes_The_Code_Is_Given_Up(
        string laidOut)
        => Assert.Null(
            CommentReturn.LayOut(
                laidOut,
                _ => laidOut,
                null,
                Parse("a /* c */ + b;")));

    [Fact]
    public void A_Line_Comment_That_Swallows_Code_Is_The_One_Taken_Out()
        => Assert.Equal(
            "/* kept */ a // c\n    + b;\n",
            CommentReturn.LayOut(
                "/* kept */ a // c + b;\n",
                root => root
                    .ToFullString()
                    .Contains(
                        "// c",
                        StringComparison.Ordinal)
                    ? "/* kept */ a // c + b;\n"
                    : "/* kept */ a + b;\n",
                null,
                Parse("/* kept */ a // c\n + b;")));

    [Theory]
    // Between two tokens of a line: inline, tight where the layout is tight.
    [InlineData(
        "a /* c */ + b;",
        "a + b;\n",
        "a /* c */ + b;\n")]
    [InlineData(
        "f(/* c */ a);",
        "f(a);\n",
        "f(/* c */ a);\n")]
    [InlineData(
        "f(a /* c */);",
        "f(a);\n",
        "f(a /* c */);\n")]
    [InlineData(
        "f(a /* c */, b);",
        "f(a, b);\n",
        "f(a /* c */, b);\n")]
    // A line comment ends its line: the rest goes one level in, a brace under the line's start.
    [InlineData(
        "a // c\n + b;",
        "a + b;\n",
        "a // c\n    + b;\n")]
    [InlineData(
        "if (a) // c\n { }",
        "if (a) { }\n",
        "if (a) // c\n{ }\n")]
    // The next token starts a line: a comment behind code stays behind it, one on a line of
    // its own goes above the token, under the blank line the layout wrote.
    [InlineData(
        "a // c\n + b;",
        "a\n    + b;\n",
        "a // c\n    + b;\n")]
    [InlineData(
        "a\n // c\n + b;",
        "a\n    + b;\n",
        "a\n    // c\n    + b;\n")]
    [InlineData(
        "a;\n // c\n b;",
        "a;\n\nb;\n",
        "a;\n\n// c\nb;\n")]
    [InlineData(
        "a; // c\n // d\n b;",
        "a;\n\nb;\n",
        "a; // c\n\n// d\nb;\n")]
    [InlineData(
        "a\n /* c */ + b;",
        "a\n    + b;\n",
        "a\n    /* c */ + b;\n")]
    // A block comment's own lines keep their columns.
    [InlineData(
        "a /* c\n  d */ + b;",
        "a + b;\n",
        "a /* c\n  d */ + b;\n")]
    // A directive has a line of its own, from column 0, and takes its partner along.
    [InlineData(
        "a\n#region r\n + b\n#endregion\n;",
        "a + b;\n",
        "a\n#region r\n    + b\n#endregion\n    ;\n")]
    // Before the first token and behind the last.
    [InlineData(
        "// c\na;",
        "a;\n",
        "// c\na;\n")]
    [InlineData(
        "a; // c",
        "a;\n",
        "a; // c\n")]
    [InlineData(
        "a;\n// c",
        "a;\n",
        "a;\n// c\n")]
    public void A_Lost_Comment_Goes_Back_Between_Its_Two_Tokens(
        string source,
        string laidOut,
        string expected)
    {
        var root
            = Parse(source);

        var returned
            = CommentReturn.LayOut(
                laidOut,
                _ => laidOut,
                null,
                root);

        Assert.Equal(
            expected,
            returned);

        Assert.Null(
            RoundTripCheck.Failure(
                returned!,
                root.SyntaxTree,
                null));
    }

    [Theory]
    [InlineData(
        "a;\n#region r\nb;\n",
        false)]
    [InlineData(
        "a;\n    #region r\nb;\n",
        true)]
    [InlineData(
        "a; // #1\n  b;\n",
        false)]
    [InlineData(
        "a;\n ",
        false)]
    public void An_Indented_Directive_Is_Noticed(
        string formatted,
        bool expected)
        => Assert.Equal(
            expected,
            CommentReturn.MayHoldAnIndentedDirective(formatted));

    [Fact]
    public void Only_The_Lost_Comment_Is_Taken_From_The_Layout()
    {
        List<string> laidOut
            = [];

        // Loses a block comment and keeps every other.
        var returned
            = CommentReturn.LayOut(
                "// kept\na + b;\n",
                root =>
                {
                    laidOut.Add(root.ToFullString());

                    return "// kept\na + b;\n";
                },
                null,
                Parse("// kept\na /* lost */ + b;"));

        Assert.Equal(
            "// kept\na /* lost */ + b;\n",
            returned);

        Assert.StartsWith(
            "// kept\n",
            Assert.Single(laidOut),
            StringComparison.Ordinal);
    }

    private static CompilationUnitSyntax Parse(
        string source)
        => (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
            .GetRoot();
}
