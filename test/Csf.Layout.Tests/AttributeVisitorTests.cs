using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.AttributeVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/> so the wiring through TypeVisitor
/// is also under test. Spec § 4.6 (each attribute on its own line) and § 4.9
/// (no <c>[A][B]</c> inline).
/// </summary>
public class AttributeVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Attribute_With_Positional_And_Named_Args_Preserves_Author_Order()
    {
        // Plan 2 preserves author order; Plan 3 will alphabetize named args.
        // Task 17: AttributeArgumentList chops chop_always per the May 9 spec
        // lock-in (parallel with ArgumentList).
        var source = "[Test(\"input\", Skip = \"x\", Reason = \"y\")] public class Foo { }";
        Assert.Equal(
            "[Test(\n    \"input\",\n    Skip = \"x\",\n    Reason = \"y\")]\npublic class Foo { }\n",
            Render(source));
    }

    [Fact]
    public void Multiple_Attributes_In_One_Bracket_Pair_Split_To_Separate_Lines()
    {
        var source = "[Fact, Trait(\"a\", \"b\")] public class FooTests { }";
        Assert.Equal(
            "[Fact]\n[Trait(\n    \"a\",\n    \"b\")]\npublic class FooTests { }\n",
            Render(source));
    }

    [Fact]
    public void Multiple_Bracket_Pairs_Each_Render_On_Own_Line()
    {
        var source = "[Fact][Trait(\"a\", \"b\")] public class FooTests { }";
        Assert.Equal(
            "[Fact]\n[Trait(\n    \"a\",\n    \"b\")]\npublic class FooTests { }\n",
            Render(source));
    }

    [Fact]
    public void Single_Attribute_Renders_On_Its_Own_Line_Above_Type()
    {
        var source = "[Serializable] public class Foo { }";
        Assert.Equal("[Serializable]\npublic class Foo { }\n", Render(source));
    }

    [Fact]
    public void Targeted_Attribute_Preserves_Target_When_Split()
    {
        // [type: A, B] applied to a class -> two lines, both keeping the type: target.
        // We use `type:` (not `assembly:`) because assembly attributes attach to the
        // compilation unit, not to a TypeDeclarationSyntax.
        var source = "[type: Serializable, Obsolete] public class Foo { }";
        Assert.Equal(
            "[type: Serializable]\n[type: Obsolete]\npublic class Foo { }\n",
            Render(source));
    }

    [Fact]
    public void Type_Without_Attributes_Renders_Unchanged()
    {
        var source = "public class Foo { }";
        Assert.Equal("public class Foo { }\n", Render(source));
    }

    private string Render(string source)
        => _renderer.Render(CSharpDocBuilder.BuildFromSource(source));
}
