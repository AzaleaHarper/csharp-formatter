using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.DestructorVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.5 (Allman braces),
/// § 4.6 (block-bodied only — expression bodies throw).
/// </summary>
public class DestructorVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Destructor_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        // Phase C / Task 11: destructor body with a single local declaration renders
        // through BlockVisitor at +1 indent.
        var source
            = "public class Foo { ~Foo() { var x = 1; } }";

        Assert
            .Equal(
                "public class Foo\n{\n    ~Foo()\n    {\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Fact]
    public void Empty_Destructor_Renders_With_Allman_Body()
    {
        var source
            = "public class Foo { ~Foo() { } }";

        Assert
            .Equal(
                "public class Foo\n{\n    ~Foo() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Destructor_Renders_Verbatim()
    {
        // Spec § 4.6 eventually rewrites `=> expr;` to a block body (Plan 3 scope).
        // Until then, Plan 2 preserves the author's expression-body form verbatim.
        var source
            = "public class Foo { ~Foo() => Console.WriteLine(); }";

        Assert
            .Equal(
                "public class Foo\n{\n    ~Foo()\n        => Console.WriteLine();\n}\n",
                Render(
                    source));
    }
}
