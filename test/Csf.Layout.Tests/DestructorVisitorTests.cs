using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.DestructorVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>: Allman braces (spec § 5), and an expression
/// body keeps its form (§ 6).
/// </summary>
public class DestructorVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Destructor_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        var source
            = "public class Foo { ~Foo() { var x = 1; } }";

        Assert.Equal(
            "public class Foo\n{\n    ~Foo()\n    {\n        var x\n            = 1;\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Empty_Destructor_Renders_With_Allman_Body()
    {
        var source
            = "public class Foo { ~Foo() { } }";

        Assert.Equal(
            "public class Foo\n{\n    ~Foo() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Expression_Bodied_Destructor_Renders_Verbatim()
    {
        // A destructor keeps the body form it was written in (spec § 6).
        var source
            = "public class Foo { ~Foo() => Console.WriteLine(); }";

        Assert.Equal(
            "public class Foo\n{\n    ~Foo()\n        => Console.WriteLine();\n}\n",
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
