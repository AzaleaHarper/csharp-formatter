using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A string the source already cut into <c>+</c> pieces is re-cut where a piece's line
/// runs past the line limit at the indent csf gave it (spec § 4.12): words move on, the
/// value stays, and nothing else is touched.
/// </summary>
public sealed class StringPieceRecutTests
{
    private const int Limit
        = 80;

    [Fact]
    public void Adds_A_Piece_Before_The_First_Operand_That_Is_Not_A_Literal()
    {
        var output
            = Recut(
                """
                        return "one two three four five six seven eight nine ten eleven twelve thirteen "
                            + name
                            + " end";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "one two three four five six seven "
                                + "eight nine ten eleven twelve thirteen "
                                + name
                                + " end";
                    """),
                output);
    }

    private static string Recut(
        string statement)
        => StringPieceRecut
            .Apply(
                lineLimit: Limit,
                parseOptions: null,
                text: Body(
                    statement));

    // Wraps a statement in a method two levels deep, as csf lays one out.
    private static string Body(
        string statement)
        => $$"""
            class C
            {
                string M(string name)
                {
            {{statement}}
                }

                static void Log(string message)
                {
                }
            }

            """
            .Replace(
                "\r\n",
                "\n");

    [Fact]
    public void Counts_What_Follows_The_Chain_And_Moves_It_With_The_Last_Words()
    {
        // The last piece fits but for the `);` after it: it is cut in two, and the `);`
        // moves on with the second part.
        var output
            = Recut(
                """
                        Log(
                            "short "
                                + "alpha beta gamma delta epsilon zeta eta theta iota kappa lam");
                """);

        Assert
            .Equal(
                Body(
                    """
                            Log(
                                "short "
                                    + "alpha beta gamma delta epsilon "
                                    + "zeta eta theta iota kappa lam");
                    """),
                output);
    }

    [Fact]
    public void Cuts_A_Text_Line_Too_Long_For_A_Piece_Between_Its_Words()
    {
        var output
            = Recut(
                """
                        return "x switch\n{\n    1 => 2, // a note that runs this line well past the width of eighty\n"
                            + "    _ => 0\n}";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "x switch\n{\n"
                                + "    1 => 2, // a note that runs this "
                                + "line well past the width of eighty\n"
                                + "    _ => 0\n}";
                    """),
                output);
    }

    [Fact]
    public void Cuts_At_The_Strings_Own_Line_Breaks_A_Line_To_A_Piece()
    {
        // Text of several lines is cut only at its line breaks, and what ends at a line
        // break opens a piece of its own rather than joining the next piece's line.
        var output
            = Recut(
                """
                        return "namespace Demo;\n\npublic class FastPath\n{\n    private object _x;\n\n"
                            + "    public void M() { }\n"
                            + "    private bool IsCondition() => true;\n\n    private void DoWork() { }\n}\n";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "namespace Demo;\n\npublic class FastPath\n{\n"
                                + "    private object _x;\n\n"
                                + "    public void M() { }\n"
                                + "    private bool IsCondition() => true;\n\n"
                                + "    private void DoWork() { }\n}\n";
                    """),
                output);
    }

    [Fact]
    public void Cuts_The_Regular_Pieces_Around_Verbatim_And_Raw_Ones()
    {
        // A verbatim or raw piece stays as written; text a regular piece hands on before one
        // goes into a new piece.
        var output
            = Recut(
                """"
                        return @"C:\temp\"
                            + "one two three four five six seven eight nine ten eleven twelve thirteen "
                            + """raw"""
                            + "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi";
                """");

        Assert
            .Equal(
                Body(
                    """"
                            return @"C:\temp\"
                                + "one two three four five six seven "
                                + "eight nine ten eleven twelve thirteen "
                                + """raw"""
                                + "alpha beta gamma delta epsilon zeta "
                                + "eta theta iota kappa lambda mu nu xi";
                    """"),
                output);
    }

    [Fact]
    public void Cuts_Words_That_Need_Several_New_Pieces_Into_Even_Shares()
    {
        var output
            = Recut(
                """
                        return "short "
                            + "one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty twenty-one twenty-two";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "short "
                                + "one two three four five six seven eight nine ten "
                                + "eleven twelve thirteen fourteen fifteen sixteen "
                                + "seventeen eighteen nineteen twenty twenty-one twenty-two";
                    """),
                output);
    }

    [Fact]
    public void Every_Recut_Keeps_The_Strings_Value_And_Fits_Its_Lines()
    {
        string[] statements =
        [
            """
                        return "one two three four five six seven eight nine ten eleven twelve thirteen "
                            + "fourteen fifteen sixteen seventeen eighteen nineteen twenty twenty-one x"
                            + "twenty-two twenty-three twenty-four twenty-five twenty-six twenty-seven";
                """,
            """
                        Log(
                            "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod "
                                + "tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim "
                                + "veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex");
                """,
        ];

        foreach (var statement in statements)
        {
            var source
                = Body(
                    statement);

            var output
                = StringPieceRecut
                    .Apply(
                        lineLimit: Limit,
                        parseOptions: null,
                        text: source);

            Assert
                .NotEqual(
                    source,
                    output);

            Assert
                .Equal(
                    LiteralValues(
                        source),
                    LiteralValues(
                        output));

            Assert
                .All(
                    output
                        .Split(
                            '\n'),
                    line => Assert.True(line.Length <= Limit, line));
        }
    }

    private static string LiteralValues(
        string source)
        => string
            .Concat(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .Where(
                        literal =>
                            literal
                                .IsKind(
                                    SyntaxKind.StringLiteralExpression))
                    .Select(
                        literal =>
                            literal
                                .Token
                                .ValueText));

    [Fact]
    public void Hands_The_Last_Pieces_Overflow_To_A_New_Piece_And_Keeps_The_First_Cut()
    {
        var output
            = Recut(
                """
                        return "short "
                            + "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "short "
                                + "alpha beta gamma delta epsilon zeta "
                                + "eta theta iota kappa lambda mu nu xi";
                    """),
                output);
    }

    [Fact]
    public void Keeps_Escapes_As_Written()
    {
        var output
            = Recut(
                """
                        return "say \"one\" two three four \\ five six seven eight nine ten eleven twelve "
                            + "end";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "say \"one\" two three four \\ five six seven eight nine ten "
                                + "eleven twelve end";
                    """),
                output);
    }

    [Fact]
    public void Leaves_A_Verbatim_Piece_Past_The_Limit_As_Written_And_Cuts_The_Rest()
    {
        var output
            = Recut(
                """
                        return @"C:\Program Files\Some Vendor\Some Product\Version Eleven\Data\Logs\"
                            + "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return @"C:\Program Files\Some Vendor\Some Product\Version Eleven\Data\Logs\"
                                + "alpha beta gamma delta epsilon zeta "
                                + "eta theta iota kappa lambda mu nu xi";
                    """),
                output);
    }

    [Theory]
    [InlineData(
        "a comment before a piece's plus",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen "
                    /* why */ + "fourteen fifteen";
        """)]
    [InlineData(
        "a comment before a later piece's plus",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen "
                    + "fourteen "
                    /* why */ + "fifteen";
        """)]
    [InlineData(
        "a text line whose only spaces are its indent",
        """
                return "(\n"
                    + "        InvokeSomethingWithAnExtremelyLongMethodNameHereAndMore(\n"
                    + "            firstArgumentValue))";
        """)]
    [InlineData(
        "a comment before the next operand's plus",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen "
                    /* why */ + name;
        """)]
    [InlineData(
        "words handed to a piece that cannot be cut, lengthening its line",
        """
                return "Read the documentation which is hosted on our website, and find it at"
                    + "https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/all/x";
        """)]
    [InlineData(
        "lines that fit",
        """
                return "one two three four five six seven eight nine ten eleven twelve "
                    + "thirteen";
        """)]
    [InlineData(
        "a lone string",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen fourteen";
        """)]
    [InlineData(
        "a word too long for any line",
        """
                return "See the documentation for the details "
                    + "https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/all/x";
        """)]
    [InlineData(
        "an overrun that would only move",
        """
                return "See https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/all/x"
                    + "and more text here";
        """)]
    [InlineData(
        "pieces after an operand that is not a literal",
        """
                return name
                    + "one two three four five six seven eight nine ten eleven twelve thirteen "
                    + "fourteen";
        """)]
    [InlineData(
        "a comment between the pieces",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen "
                    // why
                    + "fourteen fifteen";
        """)]
    [InlineData(
        "a comment after a piece",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen " // why
                    + "fourteen fifteen";
        """)]
    [InlineData(
        "pieces on one line",
        """
                return "one two three four five six seven eight nine ten eleven twelve thirteen " + "x";
        """)]
    [InlineData(
        "an escape the next piece would complete",
        """
                return "one two three four five six seven eight nine ten eleven twelve \x4"
                    + "1 more";
        """)]
    [InlineData(
        "a chain that goes on after its parenthesis",
        """
                return ("one two three four five six seven eight nine ten eleven twelve thirteen "
                    + "fourteen").Length.ToString();
        """)]
    public void Leaves_It_As_Written(
        string because,
        string statement)
    {
        var source
            = Body(
                statement);

        Assert
            .True(
                ReferenceEquals(
                    source,
                    StringPieceRecut
                        .Apply(
                            lineLimit: Limit,
                            parseOptions: null,
                            text: source)),
                because);
    }

    [Fact]
    public void Moves_The_Words_That_No_Longer_Fit_To_The_Next_Piece()
    {
        var output
            = Recut(
                """
                        return "one two three four five six seven eight nine ten eleven twelve thirteen "
                            + "fourteen fifteen";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "one two three four five six seven eight nine ten eleven twelve "
                                + "thirteen fourteen fifteen";
                    """),
                output);
    }

    [Fact]
    public void Reads_An_Escaped_Backslash_And_N_As_Text_Not_A_Line_Break()
    {
        // `\\n` is a backslash and an `n`, not a line break, so this text is cut between
        // words, as late as the line allows since the words join the next piece.
        var output
            = Recut(
                """
                        return "C:\\new folder\\notes has \x41 file that is named in a very long way indeed ok "
                            + "end";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "C:\\new folder\\notes has \x41 file that is named in a very "
                                + "long way indeed ok end";
                    """),
                output);
    }

    [Fact]
    public void Recuts_The_Branch_Its_Parse_Options_Make_Active()
    {
        var source
            = Body(
                """
                #if EXTRA
                        return "one two three four five six seven eight nine ten eleven twelve thirteen "
                            + "fourteen fifteen";
                #else
                        return "";
                #endif
                """);

        Assert
            .Same(
                source,
                StringPieceRecut
                    .Apply(
                        lineLimit: Limit,
                        parseOptions: null,
                        text: source));

        var output
            = StringPieceRecut
                .Apply(
                    Limit,
                    CSharpParseOptions
                        .Default
                        .WithPreprocessorSymbols(
                            "EXTRA"),
                    source);

        Assert
            .Contains(
                "\"one two three four five six seven eight nine ten eleven twelve \"\n            + \"thirteen fourteen fifteen\";",
                output);
    }

    [Fact]
    public void Shares_Words_Out_Knowing_The_Last_Piece_Carries_What_Follows_The_Chain()
    {
        // Without the `;` the words would fit two parts of 64; with it the last part has
        // room for 63, so they need three, and three even shares are cut.
        var output
            = Recut(
                """
                        return "short "
                            + "example letters between careful measure balance quietly another pattern reading written kitchen morning evening machine orchards";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "short "
                                + "example letters between careful measure "
                                + "balance quietly another pattern reading "
                                + "written kitchen morning evening machine orchards";
                    """),
                output);
    }
}
