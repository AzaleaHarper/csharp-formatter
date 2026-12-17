using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A string the source already cut into <c>+</c> pieces is re-cut where a piece's line
/// runs past the line limit at the indent csf gave it (spec § 12): words move on, the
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
    public void Cuts_A_Piece_On_Its_Own_When_The_Source_Cut_It_From_The_Next_Inside_A_Word()
    {
        // "at" runs straight into the URL: the URL keeps its piece, too long as it is.
        var output
            = Recut(
                """
                        return "Read the documentation which is hosted on our website, and find it at"
                            + "https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/all/x";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "Read the documentation which is "
                                + "hosted on our website, and find it at"
                                + "https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/all/x";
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
    public void Cuts_Before_A_Line_Break_When_The_Pieces_Open_With_Them()
    {
        var output
            = Recut(
                """
                        Log(
                            "Report:"
                                + "\n\tname: {name}\n\tlocation of the configuration file: {configurationPath}"
                                + "\n\tdone");
                """);

        Assert
            .Equal(
                Body(
                    """
                            Log(
                                "Report:"
                                    + "\n\tname: {name}"
                                    + "\n\tlocation of the configuration file: {configurationPath}"
                                    + "\n\tdone");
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
                    line => Assert
                        .True(
                            line.Length <= Limit,
                            line));
        }
    }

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
    public void Keeps_A_Carriage_Return_With_Its_Line_Break()
    {
        var output
            = Recut(
                """
                        Log(
                            "Report:"
                                + "\r\n\tname: {name}\r\n\tlocation of the configuration file: {path}"
                                + "\r\n\tdone");
                """);

        Assert
            .Equal(
                Body(
                    """
                            Log(
                                "Report:"
                                    + "\r\n\tname: {name}"
                                    + "\r\n\tlocation of the configuration file: {path}"
                                    + "\r\n\tdone");
                    """),
                output);
    }

    [Fact]
    public void Keeps_An_Escape_That_Ends_A_Piece_Apart_From_The_Next_Piece()
    {
        // `\x4` followed by `1` would read as `\x41`: the piece it ends is cut on its own.
        var output
            = Recut(
                """
                        return "one two three four five six seven eight nine ten eleven twelve \x4"
                            + "1 more";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "one two three four five six seven "
                                + "eight nine ten eleven twelve \x4"
                                + "1 more";
                    """),
                output);

        Assert
            .Equal(
                LiteralValues(
                    Body(
                        """
                                return "one two three four five six seven eight nine ten eleven twelve \x4"
                                    + "1 more";
                        """)),
                LiteralValues(
                    output));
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
                        literal => literal
                            .IsKind(
                                SyntaxKind.StringLiteralExpression))
                    .Select(
                        literal => literal
                            .Token
                            .ValueText));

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
    public void Keeps_Line_Breaks_At_The_End_Of_Pieces_When_Some_Pieces_End_With_Them()
    {
        // A piece opens with a line break, but another ends with one: cuts go after breaks.
        var output
            = Recut(
                """
                        return "Title\n"
                            + "\nfirst line of the paragraph\nsecond line of the paragraph, a longer one\n"
                            + "end";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "Title\n"
                                + "\nfirst line of the paragraph\n"
                                + "second line of the paragraph, a longer one\n"
                                + "end";
                    """),
                output);
    }

    [Fact]
    public void Keeps_Line_Breaks_At_The_Start_Of_Pieces_That_Open_With_Them()
    {
        // The source opens each piece with its line break: the long piece is cut between
        // words, and no piece is left holding a lone line break.
        var output
            = Recut(
                """
                        Log(
                            "Lookup finished."
                                + "\n\tfirst: {first}"
                                + "\n\tdurationSinceTheRecordWasCreated: {durationSinceTheRecordWasCreated}"
                                + "\n\tpermitted: {permitted}");
                """);

        Assert
            .Equal(
                Body(
                    """
                            Log(
                                "Lookup finished."
                                    + "\n\tfirst: {first}"
                                    + "\n\tdurationSinceTheRecordWasCreated: "
                                    + "{durationSinceTheRecordWasCreated}"
                                    + "\n\tpermitted: {permitted}");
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
        "words handed on that the next piece cannot pass on, lengthening its line",
        """
                return "x https://example.com/a/very/long/path/that/cannot/be/cut/anywhere/at/al "
                    + "one two three four five six seven eight nine ten eleven twelve thirteen";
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
    public void Never_Leaves_A_Piece_Holding_Only_A_Line_Break()
    {
        // The text's last line is empty and a cut before it would fit: the text is cut
        // between words instead, so no piece holds nothing but a line break.
        var output
            = Recut(
                """
                        return "alpha beta gamma delta epsilon zeta eta theta iota kappa lamb\n\n"
                            + "next";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "alpha beta gamma delta epsilon "
                                + "zeta eta theta iota kappa lamb\n\n"
                                + "next";
                    """),
                output);
    }

    [Fact]
    public void Never_Moves_Words_Past_The_Line_Break_That_Opens_The_Next_Piece()
    {
        // The source cut between words, but the next piece starts a new text line: the
        // words that no longer fit get a piece of their own.
        var output
            = Recut(
                """
                        Log(
                            "Summary of the run, with every value that was read from the configuration "
                                + "\n\tfirst: {first}");
                """);

        Assert
            .Equal(
                Body(
                    """
                            Log(
                                "Summary of the run, with every value "
                                    + "that was read from the configuration "
                                    + "\n\tfirst: {first}");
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

    [Fact]
    public void Words_Never_Cross_A_Cut_The_Source_Made_Inside_A_Word()
    {
        // A piece to an element: the long one is cut on its own, and the next element keeps
        // its piece.
        var output
            = Recut(
                """
                        return "<details>"
                            + "<summary class=\"dashboard-summary\">Quality assurance - wizard</summary>"
                            + "<div class=\"body\">";
                """);

        Assert
            .Equal(
                Body(
                    """
                            return "<details>"
                                + "<summary class=\"dashboard-summary\">Quality "
                                + "assurance - wizard</summary>"
                                + "<div class=\"body\">";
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
}
