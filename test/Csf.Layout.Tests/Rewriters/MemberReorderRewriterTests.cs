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
    public void Groups_In_Newspaper_Kind_Order()
    {
        // const < static field < instance field < ctor < property/indexer <
        // event < method < nested type.
        string source = """
            class C
            {
                class Nested { }
                public void M() { }
                public event System.Action E;
                public int P { get; set; }
                public C() { }
                private int _instance;
                private static int _static;
                private const int K = 1;
            }
            """;
        string output = Rewrite(source);
        int idxConst = output.IndexOf("const int K", StringComparison.Ordinal);
        int idxStatic = output.IndexOf("_static", StringComparison.Ordinal);
        int idxInstance = output.IndexOf("_instance", StringComparison.Ordinal);
        int idxCtor = output.IndexOf("public C()", StringComparison.Ordinal);
        int idxProp = output.IndexOf("int P", StringComparison.Ordinal);
        int idxEvent = output.IndexOf("event System.Action E", StringComparison.Ordinal);
        int idxMethod = output.IndexOf("void M()", StringComparison.Ordinal);
        int idxNested = output.IndexOf("class Nested", StringComparison.Ordinal);
        Assert.True(idxConst < idxStatic, "const before static field");
        Assert.True(idxStatic < idxInstance, "static field before instance field");
        Assert.True(idxInstance < idxCtor, "instance field before ctor");
        Assert.True(idxCtor < idxProp, "ctor before property");
        Assert.True(idxProp < idxEvent, "property before event");
        Assert.True(idxEvent < idxMethod, "event before method");
        Assert.True(idxMethod < idxNested, "method before nested type");
    }

    [Fact]
    public void Groups_All_Static_Fields_Together_Not_Just_Static_Readonly()
    {
        // A plain (non-readonly) static field belongs to the static-field group,
        // ahead of every instance field.
        string source = """
            class C
            {
                private int _instance;
                private static int _mutableStatic;
            }
            """;
        string output = Rewrite(source);
        Assert.True(output.IndexOf("_mutableStatic", StringComparison.Ordinal)
                  < output.IndexOf("_instance", StringComparison.Ordinal));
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
