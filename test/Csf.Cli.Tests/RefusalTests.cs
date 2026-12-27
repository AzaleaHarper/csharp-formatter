using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The sentence csf prints when it refuses a file over a comment, and the line it names: the
/// comment's line in the file as it was read. Every failure here is made by hand: an output
/// without the comment for the round-trip check, a rewriter that drops or copies one for the
/// rewriters' own check.
/// </summary>
public sealed class RefusalTests
{
    // Four fields, each under a comment the hand-made rewriters pick by its text.
    private const string Fields
        = "class C\n"
        + "{\n"
        + "    // drop one\n"
        + "    int a;\n"
        + "\n"
        + "    // keep me\n"
        + "    int b;\n"
        + "\n"
        + "    // drop two\n"
        + "    int c;\n"
        + "\n"
        + "    // twice\n"
        + "    int d;\n"
        + "}\n";

    private const string Thing
        = "class Thing\n"
        + "{\n"
        + "    int Sign(int value)\n"
        + "    {\n"
        + "        // first\n"
        + "        return value switch // only positive\n"
        + "        {\n"
        + "            > 0 => 1,\n"
        + "            _ => 0,\n"
        + "        };\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void A_Comment_A_Rewriter_Copies_Is_Named_With_The_Rewriter()
        => Assert.Equal(
            ((int?)12,
             "csf would write the comment \"// twice\" twice (CommentCopier would copy it)"),
            Refusal.For(
                CheckOf(new CommentCopier()),
                Fields));

    [Fact]
    public void A_Comment_A_Rewriter_Drops_Is_Named_Before_One_It_Copies()
        => Assert.Equal(
            ((int?)9,
             """csf cannot place the comment "// drop two" (CommentDropperAndCopier would drop it)"""),
            Refusal.For(
                CheckOf(new CommentDropperAndCopier()),
                Fields));

    [Fact]
    public void A_Comment_A_Rewriter_Drops_Is_Named_With_The_Rewriter()
        => Assert.Equal(
            ((int?)3,
             "csf cannot place the comment \"// drop one\" (CommentDropper would drop it)"),
            Refusal.For(
                CheckOf(
                    new CommentDropper("// drop one")),
                Fields));

    [Fact]
    public void A_Comment_That_Was_Never_In_The_File_Leaves_The_Checks_Own_Account()
        => Assert.Equal(
            ((int?)null,
             "comment check failed: CommentInventor would duplicate 1 ('// new')"),
            Refusal.For(
                CheckOf(new CommentInventor()),
                Fields));

    [Fact]
    public void A_Comment_The_Output_Changes_Is_Named_With_Its_Line()
        => Assert.Equal(
            ((int?)5,
             "csf would change the comment \"// first\""),
            Refusal.For(
                Failure(
                    Thing.Replace(
                        "// first",
                        "// 1st"),
                    Thing),
                Thing));

    [Fact]
    public void A_Comment_The_Output_Holds_Twice_Is_Named_With_Its_Line()
        => Assert.Equal(
            ((int?)5,
             "csf would write the comment \"// first\" twice"),
            Refusal.For(
                Failure(
                    Thing.Replace(
                        "        // first\n",
                        "        // first\n        // first\n"),
                    Thing),
                Thing));

    [Fact]
    public void A_Comment_The_Output_Lacks_Is_Named_With_Its_Line()
        => Assert.Equal(
            ((int?)6,
             "csf cannot place the comment \"// only positive\""),
            Refusal.For(
                Failure(
                    Thing.Replace(
                        " // only positive",
                        ""),
                    Thing),
                Thing));

    [Fact]
    public void A_Comment_The_Output_Moves_Is_Named_With_Its_Line()
        => Assert.Equal(
            ((int?)5,
             "csf would move the comment \"// first\""),
            Refusal.For(
                Failure(
                    Thing
                        .Replace(
                            "// first",
                            "// held")
                        .Replace(
                            "// only positive",
                            "// first")
                        .Replace(
                            "// held",
                            "// only positive"),
                    Thing),
                Thing));

    [Fact]
    public void A_Directive_That_Cannot_Be_Told_Apart_Is_One_Of_The_Directives()
    {
        var file
            = TwoOverloadsWith("#region same\n#endregion\n");

        Assert.Equal(
            ((int?)5,
             "csf would change one of the 2 directives \"#region same\" (on lines 5 and 12)"),
            Refusal.For(
                Failure(
                    TwoOverloadsWith(
                        "#region same\n#endregion\n",
                        "#region other\n#endregion\n"),
                    file),
                file));
    }

    [Fact]
    public void A_Failure_That_Is_Not_Over_A_Comment_Keeps_The_Checks_Reason_And_Names_No_Line()
        => Assert.Equal(
            ((int?)null,
             "round-trip check failed: token #17 changed: NumericLiteralToken/'1' → NumericLiteralToken/'2'"),
            Refusal.For(
                Failure(
                    Thing.Replace(
                        "=> 1,",
                        "=> 2,"),
                    Thing),
                Thing));

    [Fact]
    public void Inactive_Code_That_Cannot_Be_Told_Apart_Is_One_Of_The_Pieces()
    {
        var file
            = TwoOverloadsWith("#if NEVER\n        junk();\n#endif\n");

        Assert.Equal(
            ((int?)6,
             """csf would change one of the 2 pieces of inactive code "junk();" (on lines 6 and 14)"""),
            Refusal.For(
                Failure(
                    TwoOverloadsWith(
                        "#if NEVER\n        junk();\n#endif\n",
                        "#if NEVER\n        other();\n#endif\n"),
                    file),
                file));
    }

    // Two overloads whose parameter types differ in their order only, so that csf cannot tell
    // one's lines from the other's; `first` opens the body of the first, `second` (or else
    // `first` again) that of the second.
    private static string TwoOverloadsWith(
        string first,
        string? second = null)
        => "class C\n"
        + "{\n"
        + "    void M(int a, string b)\n"
        + "    {\n"
        + first
        + "        a.ToString();\n"
        + "    }\n"
        + "\n"
        + "    void M(string b, int a)\n"
        + "    {\n"
        + (second ?? first)
        + "        a.ToString();\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void More_Than_One_Dropped_Comment_Is_Counted_Behind_The_First()
        => Assert.Equal(
            ((int?)3,
             """csf cannot place the comment "// drop one" (CommentDropper would drop it and 1 more)"""),
            Refusal.For(
                CheckOf(
                    new CommentDropper("// drop")),
                Fields));

    [Fact]
    public void Of_Many_Comments_That_Cannot_Be_Told_Apart_Five_Lines_Are_Listed_And_The_Rest_Counted()
    {
        // Seven methods with one name and one parameter list, a comment with one text in
        // each: lines 5, 9, 13, 17, 21, 25 and 29.
        var methods
            = Enumerable.Repeat(
                "    void M(int a)\n    {\n        // same\n    }\n",
                7)
                .ToList();

        var file
            = $"class C\n{{\n{string.Concat(methods)}}}\n";

        var output
            = $"class C\n{{\n{string.Concat(methods.Take(6))}    void M(int a)\n    {{\n    }}\n}}\n";

        Assert.Equal(
            ((int?)5,
             """csf cannot place one of the 7 comments "// same" (on lines 5, 9, 13, 17, 21 and 2 more)"""),
            Refusal.For(
                Failure(
                    output,
                    file),
                file));
    }

    [Fact]
    public void Of_Two_Comments_That_Cannot_Be_Told_Apart_Both_Lines_Are_Given()
    {
        // Two overloads whose parameter types differ in their order only: a parameter
        // reorder can make either from the other, so the comment may be either one's.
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

        Assert.Equal(
            ((int?)5,
             "csf cannot place one of the 2 comments \"// same\" (on lines 5 and 10)"),
            Refusal.For(
                Failure(
                    "class C\n{\n    void M(int a, string b)\n    {\n        // same\n    }\n\n    void M(string b, int a)\n    {\n    }\n}\n",
                    Overloads),
                Overloads));
    }

    private static RoundTripFailure Failure(
        string formatted,
        string original)
    {
        var failure
            = RoundTripCheck.Failure(
                formatted,
                CSharpSyntaxTree.ParseText(original));

        Assert.NotNull(failure);

        return failure;
    }

    [Fact]
    public void Of_Two_Comments_With_One_Text_The_One_A_Rewriter_Drops_Is_Named()
    {
        // The comments are on lines 3 and 6; the rewriter drops the second.
        const string Twins
            = "class C\n{\n    // note\n    int a;\n\n    // note\n    int b;\n}\n";

        Assert.Equal(
            ((int?)6,
             "csf cannot place the comment \"// note\" (LaterCommentDropper would drop it)"),
            Refusal.For(
                CheckOf(
                    new LaterCommentDropper(),
                    Twins),
                Twins));
    }

    // What the rewriters' own check throws when `rewriter` runs over `source`.
    private static CommentCheckException CheckOf(
        CSharpSyntaxRewriter rewriter,
        string source = Fields)
    {
        var root
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
                .GetRoot();

        return Assert.Throws<CommentCheckException>(
            () => CommentConservation.Verify(
                root,
                [
                    new CommentConservation.RewriteStep(
                        MayDropComments: false,
                        Name: rewriter
                            .GetType()
                            .Name,
                        Output: rewriter.Visit(root)),
                ]));
    }

    // Writes the comment `// twice` a second time behind itself.
    private sealed class CommentCopier
        : CSharpSyntaxRewriter
    {
        public override SyntaxToken VisitToken(
            SyntaxToken token)
        {
            var copied
                = token
                    .LeadingTrivia
                    .Where(
                        trivia => trivia.ToString() == "// twice")
                    .ToList();

            return copied.Count == 0
                ? base.VisitToken(token)
                : token.WithLeadingTrivia(
                    token
                        .LeadingTrivia
                        .AddRange(copied)
                        .Add(
                            SyntaxFactory.EndOfLine("\n")));
        }
    }

    // Drops every comment whose text starts with the prefix it was given.
    private sealed class CommentDropper(
        string prefix)
        : CSharpSyntaxRewriter
    {
        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia
                .ToString()
                .StartsWith(
                    prefix,
                    StringComparison.Ordinal)
            ? default
            : base.VisitTrivia(trivia);
    }

    // Drops the comment `// drop two` and writes `// twice` a second time.
    private sealed class CommentDropperAndCopier
        : CSharpSyntaxRewriter
    {
        public override SyntaxToken VisitToken(
            SyntaxToken token)
        {
            var copied
                = token
                    .LeadingTrivia
                    .Where(
                        trivia => trivia.ToString() == "// twice")
                    .ToList();

            return copied.Count == 0
                ? base.VisitToken(token)
                : token.WithLeadingTrivia(
                    token
                        .LeadingTrivia
                        .AddRange(copied)
                        .Add(
                            SyntaxFactory.EndOfLine("\n")));
        }

        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia.ToString() == "// drop two"
            ? default
            : base.VisitTrivia(trivia);
    }

    // Puts a comment the file never had in front of the class.
    private sealed class CommentInventor
        : CSharpSyntaxRewriter
    {
        public override SyntaxToken VisitToken(
            SyntaxToken token)
            => token.IsKind(SyntaxKind.ClassKeyword)
            ? token.WithLeadingTrivia(
                SyntaxFactory.Comment("// new"),
                SyntaxFactory.EndOfLine("\n"))
            : base.VisitToken(token);
    }

    // Drops the comments that stand behind the first field, by their place in the text: the
    // check runs a rewriter a second time to find it, so it may keep no count.
    private sealed class LaterCommentDropper
        : CSharpSyntaxRewriter
    {
        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            && trivia.SpanStart > 20
            ? default
            : base.VisitTrivia(trivia);
    }
}
