using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NewspaperOrderRewriterTests
{
    [Fact]
    public void Emits_A_Type_Qualified_Private_Static_Callee_Under_Its_Caller()
    {
        // Helper is `private static`, conventionally called type-qualified —
        // C.Helper(). It is still a private sibling helper, so it must trail its
        // caller A. Zed reaches no helper. Without detecting the type-qualified
        // call the helper would be dropped from the call graph and emitted as an
        // alphabetical orphan after Zed — a different member order.
        const string source
            = """
            class C
            {
                public void Zed() { }
                public void A() { C.Helper(); }
                private static void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    private static string[] MethodOrder(
        string output)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    output);

        return syntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(
                method =>
                    method
                        .Identifier
                        .ValueText)
            .ToArray();
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new NewspaperOrderRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Emits_Private_Callees_In_First_Use_Order()
    {
        // A's body calls Second before First — the helpers trail A in that
        // first-use order, not alphabetically.
        const string source
            = """
            class C
            {
                public void A() { Second(); First(); }
                private void First() { }
                private void Second() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Second",
                    "First"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Leaves_A_Cross_Referencing_Initializer_Type_Untouched()
    {
        // A field initializer references a sibling — the syntactic
        // MemberReorderRewriter skips this type, and so must the newspaper pass.
        const string source
            = """
            class C
            {
                private int _seed = Compute();
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
                private static int Compute() => 1;
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "B",
                    "Helper",
                    "Compute"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Leaves_A_Family_Method_In_Place_When_The_Family_Is_External()
    {
        // ToString overrides System.Object.ToString — the family root lives in
        // metadata, not the formatted set. The override is pinned to its
        // original method slot; only the freely-owned methods reorder around it.
        const string source
            = """
            class C
            {
                public void Zed() { }
                public override string ToString() => "c";
                public void Abc() { }
            }
            """;

        // ToString is pinned at slot 1; Abc and Zed (owned) fill slots 0 and 2
        // alphabetically => Abc, ToString, Zed.
        Assert
            .Equal(
                [
                    "Abc",
                    "ToString",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_A_Union_Helper_Immediately_After_Its_Caller()
    {
        const string source
            = """
            union Pet(int, string)
            {
                public int A() => Helper();
                public int B() => 0;
                private int Helper() => 1;
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_An_Extension_Block_Helper_Immediately_After_Its_Caller()
    {
        const string source
            = """
            static class E
            {
                extension(int[] source)
                {
                    public int A() => source.Helper();
                    public int B() => 0;
                    private int Helper() => source.Length;
                }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_Orphan_Private_Helpers_Alphabetical_At_The_End()
    {
        const string source
            = """
            class C
            {
                public void A() { }
                private void Zeta() { }
                private void Alpha() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Alpha",
                    "Zeta"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_Shared_Helper_Under_The_Alphabetically_First_Caller()
    {
        // Helper is called by both A and B — the newspaper rule emits a shared
        // helper under the FIRST (alphabetically-first) entry point that reaches
        // it, so it follows A, ahead of B.
        const string source
            = """
            class C
            {
                public void A() { Helper(); }
                public void B() { Helper(); }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_Single_Caller_Helper_Immediately_After_Its_Caller()
    {
        // Helper is private and called only by A — newspaper rule puts it
        // right after A, ahead of the exposed method B.
        const string source
            = """
            class C
            {
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Recursively_Places_A_Helpers_Own_Helper_After_It()
    {
        const string source
            = """
            class C
            {
                public void A() { First(); }
                public void B() { }
                private void First() { Second(); }
                private void Second() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "First",
                    "Second",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Reorders_A_Family_Method_When_The_Whole_Family_Is_In_Source()
    {
        // IFoo and its implementer C are both in the file — the family is fully
        // owned, so Bar participates in the newspaper ordering like any method.
        const string source
            = """
            interface IFoo { void Bar(); }
            class C : IFoo
            {
                public void Zed() { }
                public void Bar() { }
            }
            """;

        // Bar and Zed are both entry points; alphabetical => Bar before Zed.
        // (The leading "Bar" is the interface's own declaration.)
        Assert
            .Equal(
                [
                    "Bar",
                    "Bar",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Walks_Entry_Points_In_Alphabetical_Order()
    {
        // Even when the input order is Zed-then-Abc, the newspaper walk visits
        // the entry points alphabetically; a helper used only by Abc trails Abc.
        const string source
            = """
            class C
            {
                public void Zed() { }
                public void Abc() { Helper(); }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "Helper",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }
}
