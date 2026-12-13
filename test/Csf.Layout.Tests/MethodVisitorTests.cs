using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.MethodVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.5 (Allman braces) and
/// § 4.6 (block-bodied methods only — no expression-bodied <c>=&gt;</c> in Plan 2).
/// Bodies with statements are rejected until Phase C lands <c>BlockVisitor</c>
/// (Task 11); this visitor throws for that case.
/// </summary>
public class MethodVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Empty_Method_In_Top_Level_Class_Collapses_To_One_Line()
    {
        // Plan 4 Task 24e rule 1: an empty method body renders ` { }` on the
        // header line; a populated body keeps Allman.
        var source
            = "public class C { public void M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Method_Renders_Verbatim()
    {
        // Spec § 4.6 eventually rewrites `=> expr;` to `{ return expr; }` (Plan 3
        // scope). Until then, Plan 2 preserves the author's expression-body form
        // verbatim with `=>` at +1 indent on the next line.
        var source
            = "public class C { public int M() => 0; }";

        Assert
            .Equal(
                "public class C\n{\n    public int M()\n        => 0;\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Expression_Bodied_Method_With_Object_Creation_Chops_Argument_List()
    {
        // Plan 4 Task 24g gap 1: `=> new X(args)` chops its argument list one
        // argument per line, like a regular invocation.
        var source
            = "public class C { public C M() => new C(1, 2); }";

        Assert
            .Equal(
                "public class C\n{\n    public C M()\n        => new C(\n            1,\n            2);\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Expression_Bodied_Method_With_Ternary_Chops()
    {
        // Plan 4 Task 24g gap 2: `=> cond ? a : b` chops to three lines — condition
        // on the `=>` line, `?` and `:` each leading a continuation line.
        var source
            = "public class C { public int M(int n) => n > 0 ? n : -n; }";

        Assert
            .Equal(
                "public class C\n{\n    public int M(\n        int n)\n        => n > 0\n            ? n\n            : -n;\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Generic_Method_Type_Parameters_Are_Preserved()
    {
        var source
            = "public class C { public T Identity<T>(T value) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public T Identity<T>(\n        T value) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Generic_Method_With_Constraint_Renders_Constraint_On_Indented_Line()
    {
        var source
            = """public class C { public T Identity<T>(T value) where T : class { } }""";

        Assert
            .Equal(
                "public class C\n{\n    public T Identity<T>(\n        T value)\n        where T : class { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Method_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class C { [Test] public void M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    [Test]\n    public void M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Method_With_Single_Parameter_Chops()
    {
        var source
            = "public class C { public void M(int x) { } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M(\n        int x) { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Method_With_Statements_In_Body_Renders_Through_BlockVisitor()
    {
        // Phase C / Task 11 lands BlockVisitor. A method with a single local
        // declaration body renders as Allman with the statement at +1 indent.
        var source
            = "public class C { public void M() { var x = 1; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Method_With_Uncommon_Statement_Kind_Renders()
    {
        // Plan 4 / Task 9: uncommon statement kinds (goto, labeled, checked/unchecked,
        // empty) are routed through UncommonStatementVisitor instead of throwing.
        // `checked { ... }` is the simplest representative.
        var source
            = """public class C { public void M() { checked { var x = 1; } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        checked\n        {\n            var x\n                = 1;\n        }\n    }\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Populated_Method_Body_Stays_Allman()
    {
        // Rule 1 collapses EMPTY bodies only — a body with statements keeps Allman.
        var source
            = "public class C { public void M() { var x = 1; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Static_Async_Modifiers_Are_Preserved_In_Author_Order()
    {
        // Plan 3 will normalize modifier order; Plan 2 preserves what the author wrote.
        var source
            = "public class C { public static async Task M() { } }";

        Assert
            .Equal(
                "public class C\n{\n    public static async Task M() { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Two_Methods_Are_Separated_By_A_Blank_Line()
    {
        // Plan 4 Task 24f gap 2: a function-shaped member with a body — even an
        // empty `{ }` — earns a blank line on each side, so two methods are always
        // separated by a blank.
        var source
            = """public class C { public void A() { } public void B() { } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void A() { }\n\n    public void B() { }\n}\n",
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
}
