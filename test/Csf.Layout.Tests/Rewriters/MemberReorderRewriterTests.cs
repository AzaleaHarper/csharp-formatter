using System;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class MemberReorderRewriterTests
{
    [Fact]
    public void Alphabetizes_Within_Group()
    {
        string source = "class C { public int Zed { get; } public int Alpha { get; } }";
        string output = Rewrite(source);
        Assert.True(output.IndexOf("Alpha", StringComparison.Ordinal)
                  < output.IndexOf("Zed", StringComparison.Ordinal));
    }

    [Fact]
    public void Groups_By_Kind()
    {
        string source = """
            class C
            {
                public void F() { }
                public int X { get; set; }
                private int _f;
                public C() { }
                private const int A = 1;
            }
            """;
        string output = Rewrite(source);
        int idxConst = output.IndexOf("const int A", StringComparison.Ordinal);
        int idxField = output.IndexOf("int _f", StringComparison.Ordinal);
        int idxCtor = output.IndexOf("public C()", StringComparison.Ordinal);
        int idxProp = output.IndexOf("int X", StringComparison.Ordinal);
        int idxMethod = output.IndexOf("void F()", StringComparison.Ordinal);
        Assert.True(idxConst < idxField);
        Assert.True(idxField < idxCtor);
        Assert.True(idxCtor < idxProp);
        Assert.True(idxProp < idxMethod);
    }

    [Fact]
    public void Orders_Ctors_By_Arity()
    {
        string source = """
            class C
            {
                public C(int a, int b) { }
                public C() { }
                public C(int a) { }
            }
            """;
        string output = Rewrite(source);
        int idx0 = output.IndexOf("public C()", StringComparison.Ordinal);
        int idx1 = output.IndexOf("public C(int a)", StringComparison.Ordinal);
        int idx2 = output.IndexOf("public C(int a, int b)", StringComparison.Ordinal);
        Assert.True(idx0 < idx1 && idx1 < idx2);
    }

    [Fact]
    public void Skips_Type_With_Cross_Referencing_Initializer()
    {
        // _b's initializer references sibling _a; reordering would change which
        // field initialiser runs first, so the whole type is left alone.
        string source = "class C { private int _b = _a; private int _a = 1; }";
        string output = Rewrite(source);
        Assert.True(output.IndexOf("_b", StringComparison.Ordinal)
                  < output.IndexOf("_a", StringComparison.Ordinal));
    }

    private static string Rewrite(string source)
        => new MemberReorderRewriter().Visit(
            CSharpSyntaxTree.ParseText(source).GetRoot())!.ToFullString();
}
