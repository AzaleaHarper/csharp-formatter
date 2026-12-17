using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// The semantic rewrites are held to the comment count as the syntactic ones are: a rule
/// that drops or copies a comment refuses the file, naming itself. The rules that delete
/// code together with the comments on it may drop a comment, never copy one.
/// </summary>
public sealed class SemanticCommentConservationTests
{
    private const string Source
        = "class C\n{\n    // keep me\n    int _x;\n}\n";

    [Fact]
    public void Run_Lets_A_Code_Removing_Rule_Drop_A_Comment()
    {
        var rewritten
            = Run(
                new CommentDroppingRewriter(),
                "unused_private_member");

        Assert
            .DoesNotContain(
                "keep me",
                rewritten
                    .ToFullString());
    }

    [Fact]
    public void Run_Refuses_A_Code_Removing_Rule_That_Copies_A_Comment()
    {
        var exception
            = Assert
                .Throws<InvalidOperationException>(
                    () => Run(
                        new CommentCopyingRewriter(),
                        "unused_using"));

        Assert
            .Contains(
                "the unused_using rewrite would duplicate 1 ('// keep me')",
                exception
                    .Message);
    }

    [Fact]
    public void Run_Refuses_A_Rule_That_Copies_A_Comment()
    {
        var exception
            = Assert
                .Throws<InvalidOperationException>(
                    () => Run(
                        new CommentCopyingRewriter(),
                        "comment_copier"));

        Assert
            .Contains(
                "the comment_copier rewrite would duplicate 1 ('// keep me')",
                exception
                    .Message);
    }

    [Fact]
    public void Run_Refuses_A_Rule_That_Drops_A_Comment()
    {
        var exception
            = Assert
                .Throws<InvalidOperationException>(
                    () => Run(
                        new CommentDroppingRewriter(),
                        "comment_dropper"));

        Assert
            .Contains(
                "the comment_dropper rewrite would drop 1 ('// keep me')",
                exception
                    .Message);
    }

    private static CompilationUnitSyntax Run(
        CSharpSyntaxRewriter rewriter,
        string ruleId)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    Source);

        var compilation
            = CSharpCompilation
                .Create(
                    assemblyName: "SemanticCommentConservationTests",
                    syntaxTrees: [
                        syntaxTree,
                    ]);

        SemanticRewriterPipeline pipeline
            = new(
                compilation
                    .GetSemanticModel(
                        syntaxTree),
                [
                    new RuleFactory(
                        Create: _ => rewriter,
                        Id: ruleId),
                ]);

        return pipeline
            .Run(
                (CompilationUnitSyntax)syntaxTree
                    .GetRoot(),
                out _);
    }

    private sealed class CommentCopyingRewriter
        : CSharpSyntaxRewriter
    {
        public override SyntaxToken VisitToken(
            SyntaxToken token)
            => token
                .LeadingTrivia
                .Any(
                    SyntaxKind.SingleLineCommentTrivia)
                ? token
                    .WithLeadingTrivia(
                        token
                            .LeadingTrivia
                            .AddRange(
                                token
                                    .LeadingTrivia))
                : token;
    }

    private sealed class CommentDroppingRewriter
        : CSharpSyntaxRewriter
    {
        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia
                .IsKind(
                    SyntaxKind.SingleLineCommentTrivia)
                ? default
                : base
                    .VisitTrivia(
                        trivia);
    }
}
