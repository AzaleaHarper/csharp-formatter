using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="CommentVisitor"/>. Spec § 6 — XML doc preserved as
/// written; Plan 2 preserves all comments in place. Plan 2 / Task 21.
/// </summary>
public class CommentVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Trailing_Line_Comment_Does_Not_Count_Toward_The_Width()
    {
        // The body with its comment runs past 80 columns; the comment's width is not the
        // body's, so the binary stays whole. A comment built as one DocText with its leading
        // space hid the `//` from the renderer and broke the body.
        var source
            = "public class C { public N D(N node) => first + second; // a note long enough to push this line past eighty columns\n}";

        Assert
            .Equal(
                "public class C\n{\n    public N D(\n        N node)\n        => first + second; // a note long enough to push this line past eighty columns\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Block_Comment_Preserved()
    {
        var classDeclarationSyntax
            = ParseClass(
                "/* hello */\nclass C { }");

        Assert
            .Equal(
                "/* hello */\n",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    [Fact]
    public void Every_Trailing_Comment_Of_A_Token_Is_Built()
    {
        // `A = 1, /* x */ // y`: the shape the first pass makes of an initializer entry with a
        // comment of its own and one on its comma. Only the first was built, so the second
        // pass dropped one and the round-trip check refused the file.
        var token
            = SyntaxFactory
                .ParseStatement(
                    "x++; /* x */ // y\n")
                .GetLastToken();

        Assert
            .Equal(
                " /* x */ // y",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildTrailing(
                                token)));

        Assert
            .Equal(
                " /* x */ // y",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildSameLineTrailing(
                                token)));
    }

    // The trivia inside the part set aside does not count; its first token's leading trivia
    // and its last token's trailing trivia lie outside it, and do.
    [Theory]
    [InlineData(
        "(int a, /* b */ int b) => a + b",
        true)]
    [InlineData(
        "(int a, // the first\n int b) => a + b",
        true)]
    [InlineData(
        "(int a, int b /* last */) => a + b",
        true)]
    [InlineData(
        "(int a, int b) /* why */ => a + b",
        false)]
    [InlineData(
        "async /* why */ (int a, int b) => a + b",
        false)]
    [InlineData(
        "async\n/* why */ (int a, int b) => a + b",
        false)]
    [InlineData(
        "(int a, int b) => /* sum */ a + b",
        false)]
    public void Has_Nothing_But_Whitespace_Inside_Sets_The_Part_It_Is_Told_Aside(
        string lambda,
        bool expected)
    {
        var parsed
            = (ParenthesizedLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    lambda);

        Assert
            .Equal(
                expected,
                CommentVisitor
                    .HasNothingButWhitespaceInside(
                        except: parsed
                            .ParameterList,
                        node: parsed));
    }

    [Fact]
    public void Multiple_Single_Line_Comments_Stack()
    {
        var classDeclarationSyntax
            = ParseClass(
                "// first\n// second\nclass C { }");

        Assert
            .Equal(
                "// first\n// second\n",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    [Fact]
    public void Node_With_No_Leading_Trivia_Renders_Empty()
    {
        var classDeclarationSyntax
            = ParseClass(
                "class C { }");

        Assert
            .Equal(
                "",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    [Fact]
    public void Single_Line_Comment_Emitted_On_Own_Line()
    {
        var classDeclarationSyntax
            = ParseClass(
                "// hello\nclass C { }");

        Assert
            .Equal(
                "// hello\n",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    [Fact]
    public void Xml_Doc_Multi_Line_Preserves_All_Slashes()
    {
        var source
            = "/// <summary>\n/// Does the thing.\n/// </summary>\nclass C { }";

        var classDeclarationSyntax
            = ParseClass(
                source);

        Assert
            .Equal(
                "/// <summary>\n/// Does the thing.\n/// </summary>\n",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    [Fact]
    public void Xml_Doc_Single_Line_Preserved()
    {
        var classDeclarationSyntax
            = ParseClass(
                "/// <summary>Hi.</summary>\nclass C { }");

        Assert
            .Equal(
                "/// <summary>Hi.</summary>\n",
                _renderer
                    .Render(
                        CommentVisitor
                            .BuildLeading(
                                classDeclarationSyntax)));
    }

    private static ClassDeclarationSyntax ParseClass(
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source)
            .GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .First();
}
