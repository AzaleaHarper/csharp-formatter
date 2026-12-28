using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

public class RoundTripCheckTests
{
    [Theory]
    [InlineData(
        "#if NEVER\n        var a = 1;\n\n\n        var b = 2;\n#endif\n",
        "#if NEVER\n        var a = 1;\n\n        var b = 2;\n#endif\n")]
    [InlineData(
        "#if NEVER\n\n        var a = 1;\n#endif\n",
        "#if NEVER\n        var a = 1;\n#endif\n")]
    [InlineData(
        "#if NEVER\n        var s = @\"a  \nb\";\n#endif\n",
        "#if NEVER\n        var s = @\"a\nb\";\n#endif\n")]
    public void A_Whitespace_Change_In_Disabled_Text_Fails_The_Check(
        string disabled,
        string changed)
    {
        // Disabled text is never reformatted (spec § 14) and may hold a string literal, so
        // its blank lines and trailing spaces must survive byte for byte, unlike a comment's.
        var src
            = $"class C\n{{\n    void M()\n    {{\n{disabled}    }}\n}}\n";

        var formatted
            = $"class C\n{{\n    void M()\n    {{\n{changed}    }}\n}}\n";

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                formatted,
                src);

        Assert.False(safe);

        Assert.Contains(
            "trivia body changed",
            reason);
    }

    [Fact]
    public void Identical_Sources_Are_Safe()
    {
        var src
            = "namespace Foo;\n\npublic class Bar { }\n";

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                src,
                src);

        Assert.True(safe);

        Assert.Null(reason);
    }

    [Fact]
    public void IsSafe_With_Tree_Avoids_Reparsing()
    {
        var source
            = "namespace Foo;\n\npublic class Bar { }\n";

        var syntaxTree
            = CSharpSyntaxTree.ParseText(source);

        var safe
            = RoundTripCheck.IsSafe(
                out string? reason,
                source,
                syntaxTree);

        Assert.True(safe);

        Assert.Null(reason);
    }

    // The control for the spaces at a line's end: any other change of a doc comment's text,
    // other spaces included, is still a loss.
    [Theory]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// one\n///  three\n")]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// one tw\n///  three\n")]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// onetwo\n///  three\n")]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// one two\n/// three\n")]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// one two\n")]
    [InlineData(
        "/// one two  \n///  three\n",
        "/// one two  three\n")]
    [InlineData(
        "/// one  \n///  \n/// two\n",
        "/// one\n/// two\n")]
    [InlineData(
        "/// <b>one</b>  \n",
        "/// <b></b>\n")]
    [InlineData(
        "/// <b>one</b> two \n",
        "/// <b>one</b>\n")]
    [InlineData(
        "/// one &amp; \n",
        "/// one\n")]
    [InlineData(
        "/// <a b=\"one  \n/// two\"/> \n",
        "/// <a b=\"one\n/// \"/>\n")]
    [InlineData(
        "/// one\n\n/// two\n",
        "/// one\n/// two\n")]
    [InlineData(
        "/** one  \n two */\n",
        "/** one\n */\n")]
    [InlineData(
        "/// one\t\n",
        "/// one\n")]
    public void Lost_Text_Of_A_Doc_Comment_Fails_The_Check(
        string comment,
        string changed)
    {
        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                $"{changed}public class Basket;\n",
                $"{comment}public class Basket;\n");

        Assert.False(safe);

        Assert.NotNull(reason);
    }

    [Fact]
    public void Output_With_An_Error_Directive_Is_Safe()
    {
        // #error yields CS1029 at Error severity on a complete tree; the check must not read
        // it as a parse error of the output.
        var src
            = "namespace Foo;\npublic class Bar{}\n#error not yet ported\n";

        var formatted
            = "namespace Foo;\n\npublic class Bar { }\n#error not yet ported\n";

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                formatted,
                src);

        Assert.True(
            safe,
            reason);
    }

    [Fact]
    public void Output_With_Parse_Error_Is_Unsafe()
    {
        var src
            = "namespace Foo;\n\npublic class Bar { }\n";

        var broken
            = "namespace Foo;\n\npublic class Bar { ;\n"; // unterminated brace

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                broken,
                src);

        Assert.False(safe);

        Assert.NotNull(reason);

        Assert.Contains(
            "parse error",
            reason);
    }

    [Fact]
    public void Same_Tree_Different_Whitespace_Is_Safe()
    {
        var src
            = "namespace Foo;\n\npublic class Bar { }\n";

        var formatted
            = "namespace Foo;public class Bar{}"; // ugly but structurally equivalent

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                formatted,
                src);

        Assert.True(safe);

        Assert.Null(reason);
    }

    [Theory]
    [InlineData(
        "/// one  \n/// two \n",
        "/// one\n/// two\n")]
    [InlineData(
        "/// one\n///  \n/// two\n",
        "/// one\n///\n/// two\n")]
    [InlineData(
        "/// <b>one</b>   \n",
        "/// <b>one</b>\n")]
    [InlineData(
        "/// &amp; \n",
        "/// &amp;\n")]
    [InlineData(
        "/// <![CDATA[ one  \n/// two ]]> \n",
        "/// <![CDATA[ one\n/// two ]]>\n")]
    [InlineData(
        "/** one  \n two */\n",
        "/** one\n two */\n")]
    public void Spaces_At_The_End_Of_A_Doc_Comment_Line_Do_Not_Fail_The_Check(
        string comment,
        string stripped)
    {
        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                $"{stripped}public class Basket;\n",
                $"{comment}public class Basket;\n");

        Assert.True(
            safe,
            reason);
    }

    [Fact]
    public void Structurally_Different_Output_Is_Unsafe()
    {
        var src
            = "namespace Foo;\n\npublic class Bar { }\n";

        var different
            = "namespace Foo;\n\npublic class Quux { }\n"; // class renamed

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                different,
                src);

        Assert.False(safe);

        Assert.NotNull(reason);

        // A token-stream divergence is reported as "token #N changed: <kind>/<text>".
        Assert.Contains(
            "token",
            reason);
    }

    [Fact]
    public void Trailing_Whitespace_Inside_A_Comment_Does_Not_Fail_The_Check()
    {
        // Spec § 1: trailing whitespace is stripped from every line, inside comment trivia too, but
        // Roslyn's NormalizeWhitespace keeps comment text verbatim, so a strict byte comparison of
        // the two normalized serializations would reject the strip. The check ignores per-line
        // trailing whitespace before comparing.
        const string src
            = "class C\n{\n    void M()\n    {\n        // Act  \n        var x = 1;\n    }\n}\n";

        const string formatted
            = "class C\n{\n    void M()\n    {\n        // Act\n        var x = 1;\n    }\n}\n";

        var safe
            = RoundTripCheck.IsSafe(
                out var reason,
                formatted,
                src);

        Assert.True(
            safe,
            reason);

        Assert.Null(reason);
    }
}
