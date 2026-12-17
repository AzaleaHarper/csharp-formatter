using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Exercised end-to-end via <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 5 (Allman
/// braces) and § 6 (members).
/// </summary>
public class MethodVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Empty_Method_In_Top_Level_Class_Collapses_To_One_Line()
    {
        // Spec § 5: an empty method body stays inline as ` { }`; a populated one keeps Allman.
        var source
            = "public class C { public void M() { } }";

        Assert.Equal(
            "public class C\n{\n    public void M() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Expression_Bodied_Method_Renders_Verbatim()
    {
        // Spec § 6: a method keeps the body form it was written in; `=>` starts a line one level in.
        var source
            = "public class C { public int M() => 0; }";

        Assert.Equal(
            "public class C\n{\n    public int M()\n        => 0;\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void Expression_Bodied_Method_With_Object_Creation_Chops_Argument_List()
    {
        // The body lays out as a `return` value does, so `new C(1, 2)` chops its arguments.
        var source
            = "public class C { public C M() => new C(1, 2); }";

        Assert.Equal(
            "public class C\n{\n    public C M()\n        => new C(\n            1,\n            2);\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void Expression_Bodied_Method_With_Ternary_Chops()
    {
        // A ternary body breaks in every position: condition on the `=>` line, `?` and `:` each
        // leading a continuation line.
        var source
            = "public class C { public int M(int n) => n > 0 ? n : -n; }";

        Assert.Equal(
            "public class C\n{\n    public int M(\n        int n)\n        => n > 0\n        ? n\n        : -n;\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void Generic_Method_Type_Parameters_Are_Preserved()
    {
        var source
            = "public class C { public T Identity<T>(T value) { } }";

        Assert.Equal(
            "public class C\n{\n    public T Identity<T>(\n        T value) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Generic_Method_With_Constraint_Renders_Constraint_On_Indented_Line()
    {
        var source
            = """public class C { public T Identity<T>(T value) where T : class { } }""";

        Assert.Equal(
            "public class C\n{\n    public T Identity<T>(\n        T value)\n        where T : class { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Method_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class C { [Test] public void M() { } }";

        Assert.Equal(
            "public class C\n{\n    [Test]\n    public void M() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Method_With_Single_Parameter_Chops()
    {
        var source
            = "public class C { public void M(int x) { } }";

        Assert.Equal(
            "public class C\n{\n    public void M(\n        int x) { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Method_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        var source
            = "public class C { public void M() { var x = 1; } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Method_With_Uncommon_Statement_Kind_Renders()
    {
        // `checked { ... }` stands for the uncommon statement kinds (goto, labeled, checked,
        // unchecked, empty) that go through UncommonStatementVisitor.
        var source
            = """public class C { public void M() { checked { var x = 1; } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        checked\n        {\n            var x\n                = 1;\n        }\n    }\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void Populated_Method_Body_Stays_Allman()
    {
        var source
            = "public class C { public void M() { var x = 1; } }";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Static_Async_Modifiers_Are_Preserved_In_Author_Order()
    {
        // `static async` is already in modifier order (spec § 12), so it stays as written.
        var source
            = "public class C { public static async Task M() { } }";

        Assert.Equal(
            "public class C\n{\n    public static async Task M() { }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Two_Methods_Are_Separated_By_A_Blank_Line()
    {
        // Two methods are always separated by a blank, even with empty `{ }` bodies.
        var source
            = """public class C { public void A() { } public void B() { } }""";

        Assert.Equal(
            "public class C\n{\n    public void A() { }\n\n    public void B() { }\n}\n",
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
