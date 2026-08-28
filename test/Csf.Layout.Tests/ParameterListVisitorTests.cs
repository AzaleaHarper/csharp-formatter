using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.ParameterListVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.3 (chop_always for ≥1
/// parameter): empty <c>()</c> stays inline; any non-empty list always chops with one
/// parameter per line and the closing <c>)</c> on the same line as the last parameter.
/// </summary>
/// <remarks>
/// All test sources are wrapped in <c>public class C { ... }</c> because Roslyn parses
/// loose <c>void Foo()</c> as a top-level statement, not a method declaration. Inside
/// the wrapping class the method is at indent level 1 and its parameters land at
/// level 2 (8 spaces).
/// </remarks>
public class ParameterListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Cancellation_Token_Last_Is_Preserved()
    {
        var source
            = """public class C { public void Foo(int x, CancellationToken cancellationToken) { } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo(\n        int x,\n        CancellationToken cancellationToken) { }\n}\n",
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
    public void Directive_In_Parameter_List_Is_Preserved_Verbatim()
    {
        // Issue #238: a parameter parked inside an `#if`/`#endif` in the list — common in
        // primary constructors — was dropped along with the directives by the per-parameter
        // chopper, changing the token stream. The list with interleaved directives renders
        // verbatim so every directive and parameter survives.
        var source
            = "public class C(\n    int a\n#if DEV\n   ,\n    int b\n#endif\n)\n{\n}\n";

        var rendered
            = Render(
                source);

        Assert
            .Contains(
                "#if DEV",
                rendered);

        Assert
            .Contains(
                "#endif",
                rendered);

        Assert
            .Contains(
                "int b",
                rendered);
    }

    [Fact]
    public void Empty_Parameter_List_Stays_Inline()
    {
        var source
            = "public class C { public void Foo() { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Multiple_Parameters_Each_On_Own_Line_Closing_Paren_With_Last()
    {
        var source
            = """public class C { public int Add(int a, int b, int c) { } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int Add(\n        int a,\n        int b,\n        int c) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Parameter_With_Attribute_Renders_Attribute_Inline_With_Type()
    {
        // Per spec § 4.6 attributes on parameters render inline (rather than on their
        // own line) — they live inside the chopped param list. NormalizeWhitespace
        // gives canonical spacing.
        var source
            = "public class C { public void Foo([In] int x) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo(\n        [In] int x) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Parameter_With_Default_Value_Preserves_Default()
    {
        var source
            = "public class C { public void Foo(int x = 5) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo(\n        int x = 5) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Parameter_With_Modifier_Preserves_Modifier()
    {
        var source
            = "public class C { public void Foo(out int x) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo(\n        out int x) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Single_Parameter_Chops_To_Own_Line()
    {
        var source
            = "public class C { public void Foo(int x) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void Foo(\n        int x) { }\n}\n",
                Render(
                    source));
    }
}
