using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.UsingStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 5 (Allman braces around
/// the body; bare-body <c>using (x) DoIt();</c> is wrapped in a block by
/// <c>BareEmbeddedStatementBraceRewriter</c>).
/// </summary>
/// <remarks>
/// The using-DECLARATION form (<c>using var x = GetIt();</c>) is a
/// <c>LocalDeclarationStatementSyntax</c>, NOT a <c>UsingStatementSyntax</c>; it is
/// handled by <c>LocalDeclarationVisitor</c>, which gives it the header's shape (spec § 3,
/// exception 5), and one test here checks that.
/// </remarks>
public class UsingStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Await_Using_Block_Renders()
    {
        var source
            = """public class C { public async System.Threading.Tasks.Task M() { await using (var s = GetStream()) { Use(s); } } }""";

        Assert.Equal(
            "public class C\n{\n    public async System.Threading.Tasks.Task M()\n    {\n        await using (var s = GetStream())\n        {\n            Use(\n                s);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Bare_Body_Using_Is_Wrapped_In_Allman_Braces()
    {
        // BareEmbeddedStatementBraceRewriter braces the body upstream, so it renders as the braced form
        // does (spec § 5).
        var source
            = """public class C { public void M() { using (var s = GetStream()) Use(s); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using (var s = GetStream())\n        {\n            Use(\n                s);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Chained_Using_Renders_As_Flat_Chain()
    {
        // `using (a) using (b) { ... }` — Roslyn models the inner using as the outer
        // using's body. The chain stays flat: each header on its own line, one set of
        // braces at the end.
        var source
            = """public class C { public void M(System.IDisposable a, System.IDisposable b) { using (a) using (b) { Use(a); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M(\n        System.IDisposable a,\n        System.IDisposable b)\n    {\n        using (a)\n        using (b)\n        {\n            Use(\n                a);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Block_With_Declaration_Renders_Allman()
    {
        var source
            = """public class C { public void M() { using (var s = GetStream()) { Use(s); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using (var s = GetStream())\n        {\n            Use(\n                s);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Block_With_Expression_Renders_Allman()
    {
        // The resource comes from UsingStatementSyntax.Expression rather than .Declaration. A local, not
        // a parameter, so the parameter list's chop does not clutter the expected string; spec § 8 puts
        // a blank line before the using.
        var source
            = """public class C { public void M() { System.IDisposable d = GetDisposable(); using (d) { Use(d); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        System.IDisposable d\n            = GetDisposable();\n\n        using (d)\n        {\n            Use(\n                d);\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Declaration_Keeps_A_Whole_Value_Beside_Equals()
    {
        var source
            = """public class C { public void M() { using var s = GetStream(); Use(s); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using var s = GetStream();\n\n        Use(\n            s);\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Declaration_With_Parts_Splits_At_Equals()
    {
        var source
            = """public class C { public void M() { using var s = Open(path, 1); } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using var s\n            = Open(\n                path,\n                1);\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Header_Declaration_With_Parts_Splits_At_Equals()
    {
        var source
            = """public class C { public void M() { using (var s = Open(path, 1)) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using (var s\n            = Open(\n                path,\n                1))\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Using_Header_With_Several_Declarators_Chops_After_The_Parenthesis()
    {
        var source
            = """public class C { public void M() { using (var a = Open(), b = Open(path, 1)) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        using (\n            var a = Open(),\n            b\n                = Open(\n                    path,\n                    1))\n        {\n        }\n    }\n}\n",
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
