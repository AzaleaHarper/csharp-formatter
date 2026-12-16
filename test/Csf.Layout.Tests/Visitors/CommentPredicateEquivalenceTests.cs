using Csf.Domain;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// The <c>Has*</c> predicates answer exactly the question <c>Build* is not DocEmpty</c>
/// answered before they existed: the builders place a Doc for a trivia kind if and only if
/// the predicate counts that kind. Every trivia shape the builders know is tried, on both
/// sides of a token, with the empty and whitespace-only cases.
/// </summary>
public sealed class CommentPredicateEquivalenceTests
{
    public static TheoryData<string> LeadingTrivia
        => new()
        {
            "",
            " ",
            "\n\n    ",
            "// line\n",
            "/* block */",
            "/* multi\n   line */\n",
            "/// <summary>doc</summary>\n",
            "/** doc block */\n",
            "#region R\n",
            "#endregion\n",
            "#pragma warning disable CS1591\n",
            "#nullable enable\n",
            "#if DEBUG\n#endif\n",
            "#if false\n#endif\n",
            "#if false\nint hidden;\n#endif\n",
            "#if false\n\n\n#endif\n",
            "#define X\n",
            "#line 10\n",
            "#error stop\n",
            "\n// a\n\n/* b */\n#region R\n#endregion\n",
        };

    public static TheoryData<string> TrailingTrivia
        => new()
        {
            "",
            " ",
            " // same line\n",
            " /* same line */",
            " /* a */ /* b */ // c\n",
            "\n// next line\n",
            " /* a */\n// b\n",
            "\n#region R\n",
            " \t ",
        };

    [Theory]
    [MemberData(nameof(LeadingTrivia))]
    public void Has_Leading_Comment_Or_Directive_Matches_Build_Leading(
        string trivia)
    {
        var token
            = SecondMemberFirstToken(
                trivia);

        Assert
            .Equal(
                CommentVisitor
                    .BuildLeading(
                        token) is not DocEmpty,
                CommentVisitor
                    .HasLeadingCommentOrDirective(
                        token));

        var node
            = token
                .Parent!;

        Assert
            .Equal(
                CommentVisitor
                    .BuildLeading(
                        node) is not DocEmpty,
                CommentVisitor
                    .HasLeadingCommentOrDirective(
                        node));
    }

    // The first token of the second member, so the trivia is leading trivia proper and
    // not the file's start.
    private static SyntaxToken SecondMemberFirstToken(
        string trivia)
        => CSharpSyntaxTree
            .ParseText(
                $"class C {{ int A;\n{trivia}int B; }}")
            .GetRoot()
            .DescendantTokens()
            .First(
                static token =>
                    token.Text == "int"
                    && token.GetPreviousToken().Text == ";");

    [Theory]
    [MemberData(nameof(TrailingTrivia))]
    public void Has_Trailing_Comment_Matches_Build_Trailing(
        string trivia)
    {
        var token
            = FirstMemberLastToken(
                trivia);

        Assert
            .Equal(
                CommentVisitor
                    .BuildTrailing(
                        token) is not DocEmpty,
                CommentVisitor
                    .HasTrailingComment(
                        token));

        Assert
            .Equal(
                CommentVisitor
                    .SameLineTrailingComments(
                        token) is not DocEmpty,
                CommentVisitor
                    .HasSameLineTrailingComment(
                        token));
    }

    private static SyntaxToken FirstMemberLastToken(
        string trivia)
        => CSharpSyntaxTree
            .ParseText(
                $"class C {{ int A;{trivia}\nint B; }}")
            .GetRoot()
            .DescendantTokens()
            .First(static token => token.Text == ";");
}
