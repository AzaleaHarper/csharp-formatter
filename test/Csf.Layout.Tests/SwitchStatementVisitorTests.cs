using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="Visitors.SwitchStatementVisitor"/> through <see cref="CSharpDocBuilder.BuildFromSource"/>:
/// every case body braced (spec § 5; <see cref="Rewriters.CaseBodyBraceRewriter"/> wraps bare bodies),
/// <c>case</c> one level in from <c>switch</c>, the body one more.
/// </summary>
/// <remarks>
/// Tests deliberately use parameterless methods with a local variable instead of a
/// method parameter — a single-parameter list chops to multi-line under the
/// <c>ParameterListVisitor</c> rule and would clutter the expected strings without
/// adding switch coverage.
/// </remarks>
public class SwitchStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    // A condition with parts (a call in an operand) is no pair: `when` starts the next line
    // and the condition breaks from there (spec § 3).
    [Fact]
    public void A_Case_Label_With_A_Deeper_Condition_Puts_When_On_The_Next_Line()
    {
        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n"
                + "        switch (state)\n        {\n"
                + "            case ShipmentState.Delayed\n"
                + "                when shipment.EstimatedArrivalAtTheDepot\n"
                + "                    < today\n"
                + "                        .AddDays(\n"
                + "                            -3):\n"
                + "            {\n                D();\n\n"
                + "                break;\n            }\n        }\n"
                + "    }\n}\n",
            Render(
                "public class C { public void M() { switch "
                    + "(state) { case ShipmentState.Delayed "
                    + "when shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3): { D(); break; } } } }"));
    }

    [Theory]
    [InlineData(
        "case (1, 2):",
        "            case (1,\n                  2):\n")]
    [InlineData(
        "case Point(1, 2) q when q.Ok:",
        "            case Point(1,\n                       2) q\n                when q.Ok:\n")]
    [InlineData(
        "case [1, 2]:",
        "            case [\n                1,\n                2,\n            ]:\n")]
    [InlineData(
        "case Point { X: 1 } p when p.Ok:",
        "            case Point\n                {\n                    X: 1,\n                } p\n                when p.Ok:\n")]
    [InlineData(
        "case null or Point { X: 1 }:",
        "            case null\n                or Point\n                {\n                    X: 1,\n                }:\n")]
    public void A_Case_Labels_Pattern_Breaks_From_Case_And_A_When_After_A_Broken_Pattern_Takes_Its_Own_Line(
        string label,
        string expected)
    {
        // Positional items hug `case (` or `case Point(`; list items sit one level in from
        // `case`, and a property pattern's `{` sits there too with its items one more level
        // in; after a pattern broken over lines the `when` clause takes its own line one level
        // in from `case` (spec § 3).
        var output
            = Render(
                $"public class C {{ public void M() {{ object x = null; switch (x) {{ {label} {{ A(); break; }} }} }} }}");

        Assert.True(
            output
                .Contains(
                    expected,
                    StringComparison.Ordinal),
            output);
    }

    [Fact]
    public void A_Logical_Pair_Condition_Stays_On_Its_Case_Label()
    {
        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n"
                + "        switch (x)\n        {\n"
                + "            case 1 when b && c:\n"
                + "            {\n                D();\n\n"
                + "                break;\n            }\n        }\n"
                + "    }\n}\n",
            Render(
                "public class C { public void M() { switch (x) { case 1 when b && c: { D(); break; } } } }"));
    }

    [Fact]
    public void A_Long_Compound_Case_Label_Moves_When_With_Its_Operators_One_Level_Deeper()
    {
        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n"
                + "        switch (state)\n        {\n"
                + "            case ShipmentState.Delayed\n"
                + "                when shipment.EstimatedArrivalAtTheDepot\n"
                + "                    < today\n"
                + "                        .AddDays(\n"
                + "                            -3)\n"
                + "                    && shipment.Priority > 2:\n"
                + "            {\n                D();\n\n"
                + "                break;\n            }\n        }\n"
                + "    }\n}\n",
            Render(
                "public class C { public void M() { switch "
                    + "(state) { case ShipmentState.Delayed when "
                    + "shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3) && shipment.Priority "
                    + "> 2: { D(); break; } } } }"));
    }

    [Fact]
    public void Bare_Case_Body_Is_Wrapped_In_Braces()
    {
        // Spec § 5: every case body takes braces. CaseBodyBraceRewriter wraps the bare statements in a
        // block, so it renders as a hand-braced body does.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { case 1: A(); break; } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Default_Label_With_Braced_Body_Renders()
    {
        // Default label uses the same shape as case — `default:` then braced body.
        // BlockVisitor's § 8 rule adds a blank line BEFORE the `break;` jump
        // statement; this fires identically inside a case body since the body is just
        // an ordinary BlockSyntax.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { default: { D(); break; } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            default:\n            {\n                D();\n\n                break;\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Empty_Switch_Renders()
    {
        var source
            = """public class C { public void M() { var x = 1; switch (x) { } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Multiple_Cases_With_Braced_Bodies_Render()
    {
        // BlockVisitor adds the spec § 8 blank line before each case body's `break`.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { case 1: { A(); break; } case 2: { B(); break; } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n            case 2:\n            {\n                B();\n\n                break;\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Pattern_Label_With_Braced_Body_Renders()
    {
        // A pattern label (CasePatternSwitchLabelSyntax): a smoke test.
        var source
            = """public class C { public void M() { object x = null; switch (x) { case int n: { A(); break; } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        object x\n            = null;\n\n        switch (x)\n        {\n            case int n:\n            {\n                A();\n\n                break;\n            }\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Single_Case_With_Braced_Body_Renders()
    {
        // Case body is a BlockSyntax — render directly. The case label sits at +1
        // from `switch`, the body at +1 from the label.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { case 1: { A(); break; } } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n        }\n    }\n}\n",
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
