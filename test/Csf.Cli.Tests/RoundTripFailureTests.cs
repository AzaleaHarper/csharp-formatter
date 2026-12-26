using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// What the round-trip check says about a comment or a directive the output does not hold as
/// the original does: which one, and whether it is lost, repeated, changed or moved. The
/// "output" here is written by hand, so no test leans on a gap in csf's layout.
/// </summary>
public sealed class RoundTripFailureTests
{
    private const string Original
        = "class C\n{\n    // first\n    int a;\n\n    // second\n    int b;\n\n    // third\n    int c;\n}\n";

    [Fact]
    public void A_Changed_Comment_Is_Named_As_Changed()
    {
        var failure
            = Failure(
                Original.Replace(
                    "// second",
                    "// 2nd"),
                Original);

        Assert.Equal(
            (CommentFault.Changed,
             "// second",
             "trivia body changed: '// second' → '// 2nd'"),
            (failure.Fault,
             failure
                 .Trivia
                 .ToString(),
             failure.Reason));
    }

    [Fact]
    public void A_Comment_Out_Of_Its_Turn_Is_Named_As_Moved()
    {
        var failure
            = Failure(
                "class C\n{\n    // second\n    int a;\n\n    // first\n    int b;\n\n    // third\n    int c;\n}\n",
                Original);

        Assert.Equal(
            (CommentFault.Moved,
             "// first"),
            (failure.Fault,
             failure
                 .Trivia
                 .ToString()));
    }

    [Fact]
    public void A_Directive_Whose_Text_Changed_Is_Named_Like_A_Comment()
    {
        // A region's name is no token, so the token check passes and the comment check
        // speaks. (A directive that is gone takes its tokens with it: the token check fails
        // first and names no line.)
        const string WithRegion
            = "class C\n{\n    #region Fields\n    int a;\n    #endregion\n}\n";

        var failure
            = Failure(
                WithRegion.Replace(
                    "#region Fields",
                    "#region Other"),
                WithRegion);

        Assert.Equal(
            (CommentFault.Changed,
             SyntaxKind.RegionDirectiveTrivia),
            (failure.Fault,
             failure
                 .Trivia
                 .Kind()));
    }

    [Fact]
    public void A_Failure_Over_Tokens_Names_No_Comment()
    {
        var failure
            = Failure(
                Original.Replace(
                    "int b;",
                    "long b;"),
                Original);

        Assert.Equal(
            CommentFault.None,
            failure.Fault);

        Assert.StartsWith(
            "token #",
            failure.Reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_Lost_Comment_Is_Named_With_The_Checks_Own_Reason_Beside_It()
    {
        var failure
            = Failure(
                Original.Replace(
                    "    // second\n",
                    ""),
                Original);

        Assert.Equal(
            (CommentFault.Lost,
             "// second",
             "trivia count changed: 3 → 2"),
            (failure.Fault,
             failure
                 .Trivia
                 .ToString(),
             failure.Reason));
    }

    [Fact]
    public void A_Repeated_Comment_Is_Named_By_The_Nearest_One_Before_The_Copy()
    {
        // Two comments with one text, on lines 3 and 9; the output holds the second twice.
        const string Twins
            = "class C\n{\n    // same\n    int a;\n\n    // between\n    int b;\n\n    // same\n    int c;\n}\n";

        var failure
            = Failure(
                Twins.Replace(
                    "    // same\n    int c;",
                    "    // same\n    // same\n    int c;"),
                Twins);

        Assert.Equal(
            (CommentFault.Repeated,
             9),
            (failure.Fault,
             LineOf(failure.Trivia)));
    }

    [Fact]
    public void A_Repeated_Comment_Is_Named_By_The_One_It_Copies()
    {
        var failure
            = Failure(
                Original.Replace(
                    "    // second\n",
                    "    // second\n    // second\n"),
                Original);

        Assert.Equal(
            (CommentFault.Repeated,
             "// second",
             "trivia count changed: 3 → 4"),
            (failure.Fault,
             failure
                 .Trivia
                 .ToString(),
             failure.Reason));
    }

    [Fact]
    public void Of_Two_Comments_With_One_Text_The_Missing_One_Is_Named()
    {
        const string Twins
            = "class C\n{\n    // same\n    int a;\n\n    // between\n    int b;\n\n    // same\n    int c;\n}\n";

        var withoutTheFirst
            = Failure(
                "class C\n{\n    int a;\n\n    // between\n    int b;\n\n    // same\n    int c;\n}\n",
                Twins);

        var withoutTheSecond
            = Failure(
                "class C\n{\n    // same\n    int a;\n\n    // between\n    int b;\n\n    int c;\n}\n",
                Twins);

        Assert.Equal(
            (CommentFault.Lost,
             3,
             CommentFault.Lost,
             9),
            (withoutTheFirst.Fault,
             LineOf(withoutTheFirst.Trivia),
             withoutTheSecond.Fault,
             LineOf(withoutTheSecond.Trivia)));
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

    private static int LineOf(
        SyntaxTrivia trivia)
        => trivia
            .GetLocation()
            .GetLineSpan()
            .StartLinePosition
            .Line
        + 1;

    [Fact]
    public void Output_That_Holds_Every_Comment_In_Its_Turn_Has_No_Failure()
        => Assert.Null(
            RoundTripCheck.Failure(
                Original.Replace(
                    "    // second",
                    "        //   second"),
                CSharpSyntaxTree.ParseText(Original)));
}
