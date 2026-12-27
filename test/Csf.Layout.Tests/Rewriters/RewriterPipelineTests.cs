using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RewriterPipelineTests
{
    [Fact]
    public void Array_Initializer_Rewrite_Needs_C_Sharp_12_And_Its_Rule_Enabled()
    {
        Assert.Contains(
            RewriterPipeline.For(fileScopedNamespacesAllowed: true)
                .Rewriters,
            rewriter => rewriter is ArrayInitializerToCollectionRewriter);

        Assert.DoesNotContain(
            RewriterPipeline.For(
                collectionExpressionsAllowed: false,
                fileScopedNamespacesAllowed: true)
                .Rewriters,
            rewriter => rewriter is ArrayInitializerToCollectionRewriter);

        Assert.DoesNotContain(
            RewriterPipeline.For(
                disabledRuleIds: new HashSet<string>
                {
                    "array_initializer_to_collection",
                },
                fileScopedNamespacesAllowed: true)
                .Rewriters,
            rewriter => rewriter is ArrayInitializerToCollectionRewriter);
    }

    [Fact]
    public void Default_Pipeline_Includes_Both_Rewriters()
    {
        var rewriterPipeline
            = RewriterPipeline.For(fileScopedNamespacesAllowed: true);

        Assert.Contains(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ExplicitAccessRewriter);

        Assert.Contains(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ModifierOrderRewriter);
    }

    [Fact]
    public void Empty_Property_Pattern_Rewrite_Runs_Under_Every_Language_Version()
    {
        // The rewriter itself keeps the one form that needs C# 9 (a bare type pattern
        // outside an `is`), so the pipeline carries it whatever the version.
        Assert.Contains(
            RewriterPipeline.For(fileScopedNamespacesAllowed: true)
                .Rewriters,
            rewriter => rewriter is EmptyPropertyPatternRewriter);

        Assert.Contains(
            RewriterPipeline.For(
                fileScopedNamespacesAllowed: true,
                typePatternsAllowed: false)
                .Rewriters,
            rewriter => rewriter is EmptyPropertyPatternRewriter);
    }

    [Fact]
    public void Run_Accepts_Comments_That_Only_Move_Or_Change_Case_And_Spacing()
    {
        // Member reorder moves comments with their members; the TODO canonicaliser
        // changes a marker's case and spacing. Neither drops nor copies a comment.
        var compilationUnit
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(
                "class C\n{\n    // b\n    void B() { }\n    //todo: a\n    void A() { }\n}\n")
                .GetRoot();

        var rewritten
            = RewriterPipeline.For(fileScopedNamespacesAllowed: true)
                .Run(compilationUnit)
                .ToFullString();

        Assert.Contains(
            "// b",
            rewritten);

        Assert.Contains(
            "TODO",
            rewritten);
    }

    [Fact]
    public void Run_Leaves_The_Code_Where_A_Rewrite_Would_Drop_A_Comment()
    {
        const string source
            = "class C\n{\n    // keep me\n    int _x;\n}\n";

        var rewritten
            = new RewriterPipeline(
                [
                    new CommentDroppingRewriter(),
                ])
                .Run(
                    (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
                        .GetRoot());

        Assert.Equal(
            source,
            rewritten.ToFullString());
    }

    [Fact]
    public void Run_Places_Local_Functions_In_An_Unbraced_Switch_Case_Idempotently()
    {
        // A local function in a brace-less switch case. CaseBodyBraceRewriter
        // adds the braces; LocalFunctionPlacementRewriter then places the
        // function before its first use (`var b = Helper();`). If placement
        // runs before the braces exist it can't see the case body as a block,
        // so the move only lands on the SECOND pass — formatting is then not
        // idempotent. The two passes below must produce identical text.
        var source
            = $"class C {{ void M(int x) {{ switch (x) {{ case 1: int Helper() => 42; var a = 1; var b = Helper(); break; }} }} }}";

        var firstPass
            = RewriterPipeline.Default
                .Run(
                    (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
                        .GetRoot());

        var secondPass
            = RewriterPipeline.Default
                .Run(firstPass);

        Assert.Equal(
            firstPass.ToFullString(),
            secondPass.ToFullString());
    }

    [Fact]
    public void Run_With_Default_Pipeline_Splits_Attributes()
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(
                "[A, B] class C { }")
                .GetRoot();

        var result
            = RewriterPipeline.Default
                .Run(compilationUnitSyntax);

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)result.Members[0];

        Assert.Equal(
            2,
            classDeclarationSyntax
                .AttributeLists
                .Count);
    }

    [Fact]
    public void Run_With_No_Rewriters_Is_Identity()
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText("class C { }")
                .GetRoot();

        RewriterPipeline rewriterPipeline
            = new(Array.Empty<CSharpSyntaxRewriter>());

        var result
            = rewriterPipeline.Run(compilationUnitSyntax);

        Assert.Equal(
            compilationUnitSyntax.ToFullString(),
            result.ToFullString());
    }

    [Fact]
    public void Skips_ExplicitAccessRewriter_When_Disabled_By_Rule_Id()
    {
        HashSet<string> disabledRuleIds
            = new(StringComparer.Ordinal)
            {
                "explicit_access",
            };

        var rewriterPipeline
            = RewriterPipeline.For(
                disabledRuleIds: disabledRuleIds,
                fileScopedNamespacesAllowed: true);

        Assert.DoesNotContain(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ExplicitAccessRewriter);

        Assert.Contains(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ModifierOrderRewriter);
    }

    [Fact]
    public void Skips_ModifierOrderRewriter_When_Disabled_By_Rule_Id()
    {
        HashSet<string> disabledRuleIds
            = new(StringComparer.Ordinal)
            {
                "modifier_order",
            };

        var rewriterPipeline
            = RewriterPipeline.For(
                disabledRuleIds: disabledRuleIds,
                fileScopedNamespacesAllowed: true);

        Assert.DoesNotContain(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ModifierOrderRewriter);

        Assert.Contains(
            rewriterPipeline.Rewriters,
            rewriter => rewriter is ExplicitAccessRewriter);
    }

    [Fact]
    public void The_Comment_Check_Refuses_A_Step_That_Drops_A_Comment()
    {
        var compilationUnit
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(
                "class C\n{\n    // keep me\n    int _x;\n}\n")
                .GetRoot();

        var exception
            = Assert.Throws<CommentCheckException>(
                () => CommentConservation.Verify(
                    compilationUnit,
                    [
                        new CommentConservation.RewriteStep(
                            MayDropComments: false,
                            Name: nameof(CommentDroppingRewriter),
                            Output: new CommentDroppingRewriter()
                                .Visit(compilationUnit)),
                    ]));

        Assert.Contains(
            "CommentDroppingRewriter would drop 1 ('// keep me')",
            exception.Message);

        // The exception carries what a message about the file needs: who, how many, which.
        Assert.Equal(
            ("CommentDroppingRewriter",
             1,
             0,
             "// keep me"),
            (exception.Culprit,
             exception.DroppedCount,
             exception.RepeatedCount,
             exception
                 .Trivia
                 .ToString()));
    }

    // The control for code an `#if` switches off: a step that deletes it is refused too.
    [Theory]
    [InlineData("class A\n{\n#if X\n    int b;\n#endif\n}\n")]
    [InlineData("class A\n{\n#pragma warning disable CS1\n}\n")]
    public void The_Comment_Check_Refuses_A_Step_That_Drops_A_Directive_Or_The_Code_Behind_It(
        string source)
    {
        var compilationUnit
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
                .GetRoot();

        var bare
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(
                "class A\n{\n}\n")
                .GetRoot();

        Assert.False(
            CommentConservation.Holds(
                compilationUnit,
                bare));

        Assert.Throws<CommentCheckException>(
            () => CommentConservation.Verify(
                compilationUnit,
                [
                    new CommentConservation.RewriteStep(
                        MayDropComments: false,
                        Name: "Dropping",
                        Output: bare),
                ]));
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
}
