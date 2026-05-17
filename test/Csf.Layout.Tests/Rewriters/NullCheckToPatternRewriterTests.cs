using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NullCheckToPatternRewriterTests
{
    [Fact]
    public void Leaves_User_Defined_Equality_Operator_Alone()
    {
        // O overloads `operator ==`; `o == null` calls it — NOT a null pattern.
        const string source = """
            class O
            {
                public static bool operator ==(O a, O b) => false;
                public static bool operator !=(O a, O b) => true;
                public override bool Equals(object o) => false;
                public override int GetHashCode() => 0;
                bool F(O o) { return o == null; }
            }
            """;

        Assert.Contains(
            "o == null",
            Rewrite(
                source),
            System
                .StringComparison
                .Ordinal);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(
            source);

        var semanticModel = SemanticModelProvider.ForSingleTree(
            syntaxTree);

        return new NullCheckToPatternRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Rewrites_Equals_Null_To_Is_Null()
    {
        Assert.Contains(
            "s is null",
            Rewrite(
                "class C { bool F(string s) { return s == null; } }"),
            System
                .StringComparison
                .Ordinal);
    }

    [Fact]
    public void Rewrites_Not_Equals_Null_To_Is_Not_Null()
    {
        Assert.Contains(
            "s is not null",
            Rewrite(
                "class C { bool F(string s) { return s != null; } }"),
            System
                .StringComparison
                .Ordinal);
    }

    [Fact]
    public void Rewrites_Null_On_The_Left_To_Is_Null()
    {
        Assert.Contains(
            "s is null",
            Rewrite(
                "class C { bool F(string s) { return null == s; } }"),
            System
                .StringComparison
                .Ordinal);
    }
}
