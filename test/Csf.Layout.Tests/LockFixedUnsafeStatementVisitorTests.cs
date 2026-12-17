using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Spec § 5: Allman braces around the body. A bare <c>lock</c>/<c>fixed</c> body is braced
/// upstream by <c>BareEmbeddedStatementBraceRewriter</c>; <c>unsafe</c> always has a block.
/// </summary>
public class LockFixedUnsafeStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Body_Fixed_Is_Wrapped_In_Allman_Braces()
    {
        // BareEmbeddedStatementBraceRewriter braces the single-statement body, so it renders as
        // the braced form does.
        var source
            = """public unsafe class C { public void M() { int[] a = new int[1]; fixed (int* p = &a[0]) Use(p); } }""";

        Assert.Equal(
            "public unsafe class C\n{\n    public void M()\n    {\n        int[] a\n            = new int[1];\n\n        fixed (int* p = &a[0])\n        {\n            Use(\n                p);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Bare_Body_Lock_Is_Wrapped_In_Allman_Braces()
    {
        // BareEmbeddedStatementBraceRewriter braces the single-statement body, so it renders as
        // the braced form does. A local, not a parameter, keeps parameter-list chopping out of it.
        var source
            = """public class C { public void M() { object o = new(); lock (o) DoIt(); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        object o\n            = new();\n\n        lock (o)\n        {\n            DoIt();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Fixed_Declaration_With_Parts_Splits_At_Equals()
    {
        var source
            = """public unsafe class C { public void M() { fixed (char* p = GetString(s)) { } } }""";

        Assert.Equal(
            "public unsafe class C\n{\n    public void M()\n    {\n        fixed (char* p\n            = GetString(\n                s))\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Fixed_Header_With_Several_Declarators_Chops_After_The_Parenthesis()
    {
        var source
            = """public unsafe class C { public void M() { fixed (byte* p = a, q = b) { } } }""";

        Assert.Equal(
            "public unsafe class C\n{\n    public void M()\n    {\n        fixed (\n            byte* p = a,\n            q = b)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Fixed_Statement_Renders_Allman()
    {
        // `fixed` needs an unsafe context, hence the unsafe class. Spec § 8 puts a blank line
        // before it, a block statement.
        var source
            = """public unsafe class C { public void M() { int[] a = new int[1]; fixed (int* p = &a[0]) { Use(p); } } }""";

        Assert.Equal(
            "public unsafe class C\n{\n    public void M()\n    {\n        int[] a\n            = new int[1];\n\n        fixed (int* p = &a[0])\n        {\n            Use(\n                p);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Lock_Statement_Renders_Allman()
    {
        // A local for the gate object keeps parameter-list chopping out of the expected string.
        // Spec § 8 puts a blank line before the lock, a block statement.
        var source
            = """public class C { public void M() { object o = new(); lock (o) { DoIt(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        object o\n            = new();\n\n        lock (o)\n        {\n            DoIt();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Unsafe_Block_Renders_Allman()
    {
        // UnsafeStatementSyntax.Block is not optional, so there is no bare-body case.
        var source
            = """public unsafe class C { public void M() { unsafe { Raw(); } } }""";

        Assert.Equal(
            "public unsafe class C\n{\n    public void M()\n    {\n        unsafe\n        {\n            Raw();\n        }\n    }\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
