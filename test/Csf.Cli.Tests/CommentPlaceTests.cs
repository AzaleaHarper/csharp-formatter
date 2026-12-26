using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The line of a comment in the file as it was read, found from the comment in the tree csf
/// worked on, whose members may stand in another order.
/// </summary>
public sealed class CommentPlaceTests
{
    // Two tests whose comments have the same texts, Beta before Alpha.
    private const string File
        = "class Tests\n"
        + "{\n"
        + "    void Beta()\n"
        + "    {\n"
        + "        // Arrange\n"
        + "        var b = 2;\n"
        + "        // only here\n"
        + "    }\n"
        + "\n"
        + "    void Alpha()\n"
        + "    {\n"
        + "        // Arrange\n"
        + "        var a = 1;\n"
        + "        // step\n"
        + "        a++;\n"
        + "        // step\n"
        + "        a++;\n"
        + "    }\n"
        + "}\n";

    // The same class as csf's member order has it: Alpha before Beta.
    private const string Reordered
        = "class Tests\n"
        + "{\n"
        + "    void Alpha()\n"
        + "    {\n"
        + "        // Arrange\n"
        + "        var a = 1;\n"
        + "        // step\n"
        + "        a++;\n"
        + "        // step\n"
        + "        a++;\n"
        + "    }\n"
        + "\n"
        + "    void Beta()\n"
        + "    {\n"
        + "        // Arrange\n"
        + "        var b = 2;\n"
        + "        // only here\n"
        + "    }\n"
        + "}\n";

    private static readonly int[] BothLines
        =
        [
            5,
            10,
        ];

    private static readonly string[] TwoDirectivesAndAComment
        =
        [
            "directive",
            "directive",
            "comment",
        ];

    [Fact]
    public void A_Comment_A_Rewrite_Wrote_In_Capitals_Or_Indented_Anew_Is_Still_Found()
    {
        // csf writes a to-do marker in capitals and lines a block comment's lines up anew:
        // the comment is found all the same, and quoted as the file has it.
        const string AsRead
            = "class C\n{\n    // todo: later\n    int a;\n\n    /* first\n         second */\n    int b;\n}\n";

        const string Rewritten
            = "class C\n{\n    // TODO: later\n    int a;\n\n    /* first\n       second */\n    int b;\n}\n";

        var marker
            = CommentPlace.Find(
                AsRead,
                Comment(
                    Rewritten,
                    "// TODO: later",
                    turn: 0));

        var block
            = CommentPlace.Find(
                AsRead,
                Comment(
                    Rewritten,
                    "/* first\n       second */",
                    turn: 0));

        Assert.Equal(
            (3,
             "// todo: later",
             6,
             "/* first"),
            (marker!.Line,
             marker.Text,
             block!.Line,
             block.Text));
    }

    [Fact]
    public void A_Comment_No_Longer_In_The_File_Has_No_Place()
        => Assert.Null(
            CommentPlace.Find(
                "class Tests;\n",
                Comment(
                    Reordered,
                    "// only here",
                    turn: 0)));

    [Fact]
    public void A_Comment_Whose_Text_Is_In_Two_Members_Is_Found_In_Its_Own()
    {
        // The first `// Arrange` of the reordered tree is Alpha's, which the file has second.
        var ofAlpha
            = CommentPlace.Find(
                File,
                Comment(
                    Reordered,
                    "// Arrange",
                    turn: 0));

        var ofBeta
            = CommentPlace.Find(
                File,
                Comment(
                    Reordered,
                    "// Arrange",
                    turn: 1));

        Assert.Equal(
            (12,
             0,
             5,
             0),
            (ofAlpha!.Line,
             ofAlpha
                 .OneOfLines
                 .Count,
             ofBeta!.Line,
             ofBeta
                 .OneOfLines
                 .Count));
    }

    [Fact]
    public void A_Comment_With_A_Text_Of_Its_Own_Is_Found_Though_Its_Member_Was_Renamed()
    {
        // A rewrite may rename a member (an async method gets its suffix): a comment whose
        // text no other has is found by the text alone.
        const string AsRead
            = "class C\n{\n    Task Load()\n    {\n        // read it all\n    }\n}\n";

        var found
            = CommentPlace.Find(
                AsRead,
                Comment(
                    AsRead.Replace(
                        "Load()",
                        "LoadAsync()"),
                    "// read it all",
                    turn: 0));

        Assert.Equal(
            new CommentPlace.Found(
                5,
                [],
                "// read it all"),
            found,
            FoundComparer.Instance);
    }

    [Fact]
    public void A_Comment_With_A_Text_Of_Its_Own_Is_Found_Wherever_Its_Member_Went()
    {
        var found
            = CommentPlace.Find(
                File,
                Comment(
                    Reordered,
                    "// only here",
                    turn: 0));

        Assert.Equal(
            new CommentPlace.Found(
                7,
                [],
                "// only here"),
            found,
            FoundComparer.Instance);
    }

    [Fact]
    public void A_Directive_And_A_Comment_Are_Called_What_They_Are()
    {
        var root
            = CSharpSyntaxTree.ParseText(
                "#region Fields\nclass C;\n#endregion\n// note\n")
                .GetRoot();

        var trivia
            = root
                .DescendantTrivia(descendIntoTrivia: true)
                .Where(
                    candidate => candidate.IsDirective
                        || candidate.IsKind(SyntaxKind.SingleLineCommentTrivia))
                .ToList();

        Assert.Equal(
            TwoDirectivesAndAComment,
            trivia.Select(CommentPlace.NounFor));
    }

    [Fact]
    public void A_Long_Comment_Is_Shown_By_Its_First_Line_Cut_At_Sixty()
    {
        var longLine
            = $"// {new string('x', 80)}";

        var block
            = Comment(
                "class C\n{\n    /* first line\n       second line */\n    int a;\n}\n",
                "/* first line\n       second line */",
                turn: 0);

        Assert.Equal(
            ($"{longLine[..60]}…",
             "/* first line"),
            (CommentPlace.Shown(
                 Comment(
                     $"{longLine}\nclass C;\n",
                     longLine,
                     turn: 0)),
             CommentPlace.Shown(block)));
    }

    [Fact]
    public void Of_Comments_With_One_Text_In_One_Member_The_Turn_Decides()
    {
        var second
            = CommentPlace.Find(
                File,
                Comment(
                    Reordered,
                    "// step",
                    turn: 1));

        Assert.Equal(
            (16,
             0),
            (second!.Line,
             second
                 .OneOfLines
                 .Count));
    }

    [Fact]
    public void The_Turn_Counts_A_Members_Own_Comments_And_Not_Those_Of_A_Member_Inside_It()
    {
        // The comment before the outer class's closing brace is that class's own; the one
        // with the same text in the class inside it does not count before it.
        const string Nested
            = "class Outer\n{\n    class Inner\n    {\n        // end\n    }\n\n    // end\n}\n";

        var found
            = CommentPlace.Find(
                Nested,
                Comment(
                    Nested,
                    "// end",
                    turn: 1));

        Assert.Equal(
            new CommentPlace.Found(
                8,
                [],
                "// end"),
            found,
            FoundComparer.Instance);
    }

    [Fact]
    public void Two_Members_That_Cannot_Be_Told_Apart_Give_Every_Line_It_May_Be_On()
    {
        // Two overloads with the same parameter types in another order: a parameter reorder
        // may have made either from the other, so the comment may be either one's.
        const string Overloads
            = "class C\n"
            + "{\n"
            + "    void M(int a, string b)\n"
            + "    {\n"
            + "        // same\n"
            + "    }\n"
            + "\n"
            + "    void M(string b, int a)\n"
            + "    {\n"
            + "        // same\n"
            + "    }\n"
            + "}\n";

        var found
            = CommentPlace.Find(
                Overloads,
                Comment(
                    Overloads,
                    "// same",
                    turn: 1));

        Assert.Equal(
            5,
            found!.Line);

        Assert.Equal(
            BothLines,
            found.OneOfLines);
    }

    // The `turn`-th comment with `text` in the tree of `source`.
    private static SyntaxTrivia Comment(
        string source,
        string text,
        int turn)
        => CSharpSyntaxTree.ParseText(source)
            .GetRoot()
            .DescendantTrivia(descendIntoTrivia: true)
            .Where(
                trivia => trivia.ToString() == text)
            .ElementAt(turn);

    private sealed class FoundComparer
        : IEqualityComparer<CommentPlace.Found?>
    {
        public static readonly FoundComparer Instance
            = new();

        public bool Equals(
            CommentPlace.Found? left,
            CommentPlace.Found? right)
            => left is not null
            && right is not null
            && left.Line == right.Line
            && left.Text == right.Text
            && left
                .OneOfLines
                .SequenceEqual(right.OneOfLines);

        public int GetHashCode(
            CommentPlace.Found? found)
            => found?.Line ?? 0;
    }
}
