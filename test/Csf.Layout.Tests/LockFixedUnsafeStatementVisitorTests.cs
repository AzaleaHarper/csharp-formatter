using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.LockFixedUnsafeStatementVisitor"/>, exercised
/// end-to-end via <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 5 (Allman
/// braces around the body; bare-body <c>lock</c>/<c>fixed</c> is braced upstream by
/// <c>BareEmbeddedStatementBraceRewriter</c>; <c>unsafe</c> always has a Block per
/// language rules).
/// </summary>
public class LockFixedUnsafeStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bare_Body_Fixed_Is_Wrapped_In_Allman_Braces()
    {
        // Bare-body fixed (no braces) — BareEmbeddedStatementBraceRewriter wraps the
        // single-statement body in a block; rendered identically to the braced form.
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
        // Bare-body lock (no braces) — BareEmbeddedStatementBraceRewriter wraps the
        // single-statement body in a block; rendered identically to the braced form.
        // Local variable instead of method parameter so the test doesn't get tangled
        // in parameter-list chopping.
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
        // `fixed (T* p = ...)` — requires `unsafe` context on the containing class.
        // Spec § 8 inserts a blank line before the fixed since it is a block
        // statement.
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
        // `lock (expr) { body }` — Allman, expression rendered inline. Local variable
        // for the gate object so the parameter-list chop_always rule doesn't clutter
        // the expected string. Spec § 8 inserts a blank line before the lock since
        // it is a block statement.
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
        // `unsafe { body }` — no parenthesized header. UnsafeStatementSyntax.Block is
        // not optional per the language, so there is no bare-body case to throw on.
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
