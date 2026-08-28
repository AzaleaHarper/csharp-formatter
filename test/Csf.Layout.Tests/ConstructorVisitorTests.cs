using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.ConstructorVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.3 (chop_always parameter
/// list), § 4.5 (Allman braces; <c>: base(...)</c> initializer indented +1 on its own
/// line), § 4.6 (block-bodied only — expression bodies throw).
/// </summary>
public class ConstructorVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Ctor_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class Foo { [Test] public Foo() { } }";

        Assert
            .Equal(
                "public class Foo\n{\n    [Test]\n    public Foo() { }\n}\n",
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
    public void Ctor_With_Base_Initializer_Renders_On_Own_Indented_Line()
    {
        // Spec § 4.5: `: base(x)` on its own line at +1 indent below the constructor
        // header. Param list also chops per § 4.3. Plan 4 Task 24f gap 3: the
        // initializer argument list chops one argument per line like any other.
        var source
            = """public class Foo : Bar { public Foo(int x) : base(x) { } }""";

        Assert
            .Equal(
                "public class Foo\n    : Bar\n{\n    public Foo(\n        int x)\n        : base(\n            x) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Ctor_With_Parameters_Chops_The_Param_List()
    {
        var source
            = "public class Foo { public Foo(int x, int y) { } }";

        Assert
            .Equal(
                "public class Foo\n{\n    public Foo(\n        int x,\n        int y) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Ctor_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        // Phase C / Task 11: ctor body with a single local declaration renders through
        // BlockVisitor at +1 indent.
        var source
            = "public class Foo { public Foo() { var x = 1; } }";

        Assert
            .Equal(
                "public class Foo\n{\n    public Foo()\n    {\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Ctor_With_This_Initializer_Renders_On_Own_Indented_Line()
    {
        // `: this(...)` follows the same § 4.5 rule as `: base(...)`. An empty
        // initializer argument list stays inline. MemberReorderRewriter (Plan 3
        // Task 12) orders constructors by ascending arity, so the parameterless
        // constructor renders first. Plan 4 Task 24f gap 2: a blank line separates
        // the two constructors.
        var source
            = """public class Foo { public Foo(int x) : this() { } public Foo() { } }""";

        Assert
            .Equal(
                "public class Foo\n{\n    public Foo() { }\n\n    public Foo(\n        int x)\n        : this() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Empty_Parameterless_Ctor_Renders_Inline_Header_With_Allman_Body()
    {
        var source
            = "public class Foo { public Foo() { } }";

        Assert
            .Equal(
                "public class Foo\n{\n    public Foo() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Ctor_Renders_Verbatim()
    {
        // Spec § 4.6 eventually rewrites `=> expr;` to a block body (Plan 3 scope).
        // Until then, Plan 2 preserves the author's expression-body form verbatim.
        // Plan 4 Task 24f gap 2: a blank line separates the field from the ctor.
        var source
            = """public class Foo { private int _x; public Foo(int x) => _x = x; }""";

        Assert
            .Equal(
                "public class Foo\n{\n    private int _x;\n\n    public Foo(\n        int x)\n        => _x = x;\n}\n",
                Render(
                    source));
    }
}
