using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="Visitors.OperatorVisitor"/> through <see cref="CSharpDocBuilder.BuildFromSource"/>:
/// operator and conversion operator declarations, their parameter lists (spec § 3) and Allman
/// bodies (§ 5).
/// </summary>
public class OperatorVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Binary_Operator_Renders_With_Chopped_Param_List()
    {
        var source
            = """public class V { public static V operator +(V a, V b) { } }""";

        Assert.Equal(
            "public class V\n{\n    public static V operator +(\n        V a,\n        V b) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Checked_Binary_Operator_Keeps_Its_Checked_Keyword()
    {
        var source
            = """public class V { public static V operator checked +(V a, V b) { } }""";

        Assert.Equal(
            "public class V\n{\n    public static V operator checked +(\n        V a,\n        V b) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Checked_Explicit_Conversion_Operator_Keeps_Its_Checked_Keyword()
    {
        var source
            = """public class V { public static explicit operator checked int(V v) { } }""";

        Assert.Equal(
            "public class V\n{\n    public static explicit operator checked int(\n        V v) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Checked_Interface_Operator_Keeps_Its_Checked_Keyword()
    {
        var source
            = """public interface I<T> { static abstract T operator checked -(T a); }""";

        Assert.Equal(
            "public interface I<T>\n{\n    abstract static T operator checked -(\n        T a);\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Conversion_Operator_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = """public class V { [Test] public static implicit operator int(V v) { } }""";

        Assert.Equal(
            "public class V\n{\n    [Test]\n    public static implicit operator int(\n        V v) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Explicit_Conversion_Operator_Renders_Header_With_Target_Type()
    {
        var source
            = """public class V { public static explicit operator int(V v) { } }""";

        Assert.Equal(
            "public class V\n{\n    public static explicit operator int(\n        V v) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Explicit_Interface_Conversion_Operator_Keeps_Its_Interface()
    {
        var source
            = """public struct V : I<V> { static explicit I<V>.operator checked int(V v) { } }""";

        Assert.Equal(
            "public struct V\n    : I<V>\n{\n    static explicit I<V>.operator checked int(\n        V v) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Explicit_Interface_Operator_Keeps_Its_Interface()
    {
        // Without `IAdd<S>.` the implementation would become an ordinary operator.
        var source
            = """public struct V : I<V> { static V I<V>.operator +(V a, V b) { } }""";

        Assert.Equal(
            "public struct V\n    : I<V>\n{\n    static V I<V>.operator +(\n        V a,\n        V b) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Expression_Bodied_Operator_Renders_Verbatim()
    {
        // Spec § 6: a body keeps the form it was written in, block or expression.
        var source
            = """public class V { public static V operator +(V a, V b) => a; }""";

        Assert.Equal(
            "public class V\n{\n    public static V operator +(\n        V a,\n        V b)\n        => a;\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Implicit_Conversion_Operator_Renders_Header_With_Target_Type()
    {
        var source
            = """public class V { public static implicit operator int(V v) { } }""";

        Assert.Equal(
            "public class V\n{\n    public static implicit operator int(\n        V v) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Operator_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        var source
            = """public class V { public static V operator +(V a, V b) { return a; } }""";

        Assert.Equal(
            "public class V\n{\n    public static V operator +(\n        V a,\n        V b)\n    {\n        return a;\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Unary_Operator_Renders_With_Single_Chopped_Param()
    {
        var source
            = "public class V { public static V operator -(V a) { } }";

        Assert.Equal(
            "public class V\n{\n    public static V operator -(\n        V a) { }\n}\n",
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
