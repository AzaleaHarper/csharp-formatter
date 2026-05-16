using System.Linq;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NewspaperOrderRewriterTests
{
    [Fact]
    public void Places_Single_Caller_Helper_Immediately_After_Its_Caller()
    {
        // Helper is private and called only by A — newspaper rule puts it
        // right after A, ahead of the exposed method B.
        const string source = """
            class C
            {
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
            }
            """;
        Assert.Equal(["A", "Helper", "B"], MethodOrder(Rewrite(source)));
    }

    [Fact]
    public void Places_Shared_Helper_After_Lexically_Last_Caller()
    {
        // Helper is called by both A and B — it follows the lexically-last
        // caller (B).
        const string source = """
            class C
            {
                public void A() { Helper(); }
                public void B() { Helper(); }
                private void Helper() { }
            }
            """;
        Assert.Equal(["A", "B", "Helper"], MethodOrder(Rewrite(source)));
    }

    [Fact]
    public void Places_Orphan_Private_Helpers_Alphabetical_At_The_End()
    {
        const string source = """
            class C
            {
                public void A() { }
                private void Zeta() { }
                private void Alpha() { }
            }
            """;
        Assert.Equal(["A", "Alpha", "Zeta"], MethodOrder(Rewrite(source)));
    }

    [Fact]
    public void Recursively_Places_A_Helpers_Own_Helper_After_It()
    {
        const string source = """
            class C
            {
                public void A() { First(); }
                public void B() { }
                private void First() { Second(); }
                private void Second() { }
            }
            """;
        Assert.Equal(["A", "First", "Second", "B"], MethodOrder(Rewrite(source)));
    }

    [Fact]
    public void Leaves_A_Cross_Referencing_Initializer_Type_Untouched()
    {
        // A field initializer references a sibling — the syntactic
        // MemberReorderRewriter skips this type, and so must the newspaper pass.
        const string source = """
            class C
            {
                private int _seed = Compute();
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
                private static int Compute() => 1;
            }
            """;
        Assert.Equal(["A", "B", "Helper", "Compute"], MethodOrder(Rewrite(source)));
    }

    private static string[] MethodOrder(string output)
    {
        var tree = CSharpSyntaxTree.ParseText(output);
        return tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(method => method.Identifier.ValueText)
            .ToArray();
    }

    private static string Rewrite(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var model = SemanticModelProvider.ForSingleTree(tree);
        return new NewspaperOrderRewriter(model).Visit(tree.GetRoot())!.ToFullString();
    }
}
