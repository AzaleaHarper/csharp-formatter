using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.SwitchStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.3 (case body always
/// braces — even when single statement; <c>case</c> indented +1 from <c>switch</c>,
/// body +1 from <c>case</c>; bare-case bodies are wrapped by
/// <see cref="Rewriters.CaseBodyBraceRewriter"/> — Plan 4 Task 3).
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

    [Fact]
    public void A_Case_Label_That_Fits_Stays_On_One_Line_Even_With_A_Compound_Condition()
    {
        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n"
                    + "        switch (x)\n        {\n"
                    + "            case 1 when b && c:\n"
                    + "            {\n                D();\n\n"
                    + "                break;\n            }\n        }\n"
                    + "    }\n}\n",
                Render(
                    "public class C { public void M() { switch (x) { case 1 when b && c: { D(); break; } } } }"));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    // Her ruling 2026-12-13: a case label too long for its line breaks before `when`.
    [Fact]
    public void A_Case_Label_Too_Long_For_Its_Line_Puts_When_On_The_Next_Line()
    {
        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n"
                    + "        switch (shipment.State)\n        {\n"
                    + "            case ShipmentState.Delayed\n"
                    + "                when "
                    + "shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3):\n"
                    + "            {\n                D();\n\n"
                    + "                break;\n            }\n        }\n"
                    + "    }\n}\n",
                Render(
                    "public class C { public void M() { switch "
                        + "(shipment.State) { case ShipmentState.Delayed "
                        + "when shipment.EstimatedArrivalAtTheDepot "
                        + "< today.AddDays(-3): { D(); break; } } } }"));
    }

    [Fact]
    public void A_Long_Compound_Case_Label_Moves_When_With_Its_Operators_One_Level_Deeper()
    {
        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n"
                    + "        switch (shipment.State)\n        {\n"
                    + "            case ShipmentState.Delayed\n"
                    + "                when "
                    + "shipment.EstimatedArrivalAtTheDepot "
                    + "< today.AddDays(-3)\n"
                    + "                    && shipment.Priority > 2:\n"
                    + "            {\n                D();\n\n"
                    + "                break;\n            }\n        }\n"
                    + "    }\n}\n",
                Render(
                    "public class C { public void M() { switch "
                        + "(shipment.State) { case ShipmentState.Delayed when "
                        + "shipment.EstimatedArrivalAtTheDepot "
                        + "< today.AddDays(-3) && shipment.Priority "
                        + "> 2: { D(); break; } } } }"));
    }

    [Fact]
    public void Bare_Case_Body_Is_Wrapped_In_Braces()
    {
        // Spec § 4.3 mandates braces around every case body. CaseBodyBraceRewriter
        // (Plan 4 Task 3) wraps the bare statement list in a BlockSyntax so it renders
        // identically to a hand-braced case body.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { case 1: A(); break; } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Default_Label_With_Braced_Body_Renders()
    {
        // Default label uses the same shape as case — `default:` then braced body.
        // BlockVisitor's § 4.8 rule adds a blank line BEFORE the `break;` jump
        // statement; this fires identically inside a case body since the body is just
        // an ordinary BlockSyntax.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { default: { D(); break; } } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            default:\n            {\n                D();\n\n                break;\n            }\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Empty_Switch_Renders()
    {
        // No sections — just `switch (expr)` with empty braces.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Multiple_Cases_With_Braced_Bodies_Render()
    {
        // The acceptance shape from the plan, modulo the spec § 4.8 blank-before-break
        // that BlockVisitor adds inside each case body.
        var source
            = """public class C { public void M() { var x = 1; switch (x) { case 1: { A(); break; } case 2: { B(); break; } } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n            case 2:\n            {\n                B();\n\n                break;\n            }\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Pattern_Label_With_Braced_Body_Renders()
    {
        // CasePatternSwitchLabelSyntax — pattern matching. Smoke-test that the visitor
        // renders the label text via NormalizeWhitespace.
        var source
            = """public class C { public void M() { object x = null; switch (x) { case int n: { A(); break; } } } }""";

        Assert
            .Equal(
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

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        var x\n            = 1;\n\n        switch (x)\n        {\n            case 1:\n            {\n                A();\n\n                break;\n            }\n        }\n    }\n}\n",
                Render(
                    source));
    }
}
