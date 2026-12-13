using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CompoundAssignmentRewriterTests
{
    [Fact]
    public void Folds_Add_With_Literal()
    {
        // x = x + 1 → x += 1: plain local, binary left is the LHS, side-effect-free.
        var output
            = Rewrite(
                "class C { void M(int x) { x = x + 1; } }");

        Assert
            .Contains(
                "x += 1",
                output);

        Assert
            .DoesNotContain(
                "x = x + 1",
                output);
    }

    [Fact]
    public void Folds_Member_Access_Chain_Of_Identifiers()
    {
        // this.n = this.n - 1 → this.n -= 1: an all-identifier chain is side-effect-free.
        var output
            = Rewrite(
                "class C { int n; void M() { this.n = this.n - 1; } }");

        Assert
            .Contains(
                "this.n -= 1",
                output);

        Assert
            .DoesNotContain(
                "this.n = this.n - 1",
                output);
    }

    [Fact]
    public void Folds_Multiply_With_Variable()
    {
        // x = x * y → x *= y.
        var output
            = Rewrite(
                "class C { void M(int x, int y) { x = x * y; } }");

        Assert
            .Contains(
                "x *= y",
                output);

        Assert
            .DoesNotContain(
                "x = x * y",
                output);
    }

    [Fact]
    public void Folds_Shift_Operator()
    {
        // x = x << 2 → x <<= 2: the shift operators are in scope (>>> is not).
        var output
            = Rewrite(
                "class C { void M(int x) { x = x << 2; } }");

        Assert
            .Contains(
                "x <<= 2",
                output);
    }

    [Fact]
    public void Keeps_Element_Access_Target()
    {
        // a[i] = a[i] + 1: an indexer read can have side effects and `+=` would evaluate the
        // index once where `a[i] = a[i] + 1` evaluates it twice — not provably equivalent.
        var output
            = Rewrite(
                "class C { void M(int[] a, int i) { a[i] = a[i] + 1; } }");

        Assert
            .Contains(
                "a[i] = a[i] + 1",
                output);

        Assert
            .DoesNotContain(
                "a[i] +=",
                output);
    }

    [Fact]
    public void Keeps_Left_Associative_Chain()
    {
        // x = x + y + z parses as x = (x + y) + z; the binary's left is (x + y), not x, so
        // the self-assignment shape does not hold — keep it.
        var output
            = Rewrite(
                "class C { void M(int x, int y, int z) { x = x + y + z; } }");

        Assert
            .Contains(
                "x = x + y + z",
                output);

        Assert
            .DoesNotContain(
                "x +=",
                output);
    }

    [Fact]
    public void Keeps_Object_Initializer_Member()
    {
        // new C { P = P | F } is an object-initializer member, not an assignment statement;
        // a compound assignment is illegal there (CS0747), so the `=` must NOT fold.
        var output
            = Rewrite(
                """class C { public int P { get; set; } const int F = 1; C Make() => new C { P = P | F }; }""");

        Assert
            .Contains(
                "P = P | F",
                output);

        Assert
            .DoesNotContain(
                "P |=",
                output);
    }

    [Fact]
    public void Keeps_When_Left_Operand_Is_Not_The_Target()
    {
        // x = y + x: the binary's left is y, not the assignment target x — folding to x += y
        // would be wrong (it would mean x = x + y), so keep the assignment as written.
        var output
            = Rewrite(
                "class C { void M(int x, int y) { x = y + x; } }");

        Assert
            .Contains(
                "x = y + x",
                output);

        Assert
            .DoesNotContain(
                "x +=",
                output);
    }

    [Fact]
    public void Keeps_With_Expression_Initializer_Member()
    {
        // `r with { P = P | F }` is a with-initializer member; a compound assignment is
        // illegal there (CS0747) and an init-only property cannot be compound-assigned
        // (CS8852), so the `=` must NOT fold. This is the corpus-found regression.
        var output
            = Rewrite(
                "record R(int P) { const int F = 1; R Toggle() => this with { P = P | F }; }");

        Assert
            .Contains(
                "P = P | F",
                output);

        Assert
            .DoesNotContain(
                "P |=",
                output);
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

        return new CompoundAssignmentRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }
}
