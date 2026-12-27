using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// The semantic rewrites are held to the comment count as the syntactic ones are: where a rule
/// would drop or copy a comment, the code stays as it is written. The rules that delete code
/// together with the comments on it may drop a comment, never copy one.
/// </summary>
public sealed class SemanticCommentConservationTests
{
    private const string Source
        = "class C\n{\n    // keep me\n    int _x;\n}\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_Leaves_The_Code_Where_A_Rule_Would_Drop_Or_Copy_A_Comment(
        bool copies)
        => Assert.Equal(
            Source,
            Run(
                copies
                    ? new CommentCopyingRewriter()
                    : new CommentDroppingRewriter(),
                "some_rule")
                .ToFullString());

    [Fact]
    public void Run_Lets_A_Code_Removing_Rule_Drop_A_Comment()
    {
        var rewritten
            = Run(
                new CommentDroppingRewriter(),
                "unused_private_member");

        Assert.DoesNotContain(
            "keep me",
            rewritten.ToFullString());
    }

    [Fact]
    public void Run_Refuses_A_Code_Removing_Rule_That_Copies_A_Comment()
    {
        var exception
            = Assert.Throws<CommentCheckException>(
                () => Run(
                    new CommentCopyingRewriter(),
                    "unused_using"));

        Assert.Contains(
            "the unused_using rewrite would duplicate 1 ('// keep me')",
            exception.Message);
    }

    [Fact]
    public void Run_Rewrites_The_Other_Places_Of_A_Rule_That_Would_Drop_A_Comment()
        => Assert.Equal(
            "class C\n{\n    object a = new /* why */ object();\n    object b = Made();\n}\n",
            Run(
                new CreationToCallRewriter(),
                "some_rule",
                "class C\n{\n    object a = new /* why */ object();\n    object b = new object();\n}\n")
                .ToFullString());

    private static CompilationUnitSyntax Run(
        CSharpSyntaxRewriter rewriter,
        string ruleId,
        string source = Source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(source);

        var compilation
            = CSharpCompilation.Create(
                assemblyName: "SemanticCommentConservationTests",
                syntaxTrees: [
                    syntaxTree,
                ]);

        SemanticRewriterPipeline pipeline
            = new(
                compilation.GetSemanticModel(syntaxTree),
                [
                    new RuleFactory(
                        Create: _ => rewriter,
                        Id: ruleId),
                ]);

        return pipeline.Run(
            (CompilationUnitSyntax)syntaxTree.GetRoot(),
            out _);
    }

    private sealed class CommentCopyingRewriter
        : CSharpSyntaxRewriter
    {
        public override SyntaxToken VisitToken(
            SyntaxToken token)
            => token
                .LeadingTrivia
                .Any(SyntaxKind.SingleLineCommentTrivia)
            ? token.WithLeadingTrivia(
                token
                    .LeadingTrivia
                    .AddRange(token.LeadingTrivia))
            : token;
    }

    private sealed class CommentDroppingRewriter
        : CSharpSyntaxRewriter
    {
        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            ? default
            : base.VisitTrivia(trivia);
    }

    // Every `new T()` becomes `Made()`, whatever stands inside it.
    private sealed class CreationToCallRewriter
        : CommentKeepingRewriter
    {
        public override SyntaxNode VisitObjectCreationExpression(
            ObjectCreationExpressionSyntax node)
            => SyntaxFactory.ParseExpression("Made()")
                .WithTriviaFrom(node);
    }
}
