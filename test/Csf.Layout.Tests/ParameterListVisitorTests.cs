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

    // A comment outside the default value does not keep it on its line.
    [Fact]
    public void A_Comment_Before_The_Type_Does_Not_Keep_A_Long_Default_On_Its_Line()
        => Assert
            .Equal(
                "public class C\n{\n    public void Run(\n        [Required] /* every role */ CrewPositions roles\n            = CrewPositions.Quartermaster\n                | CrewPositions.Pilot\n                | CrewPositions.Steward) { }\n}\n",
                Render(
                    "public class C { public void Run([Required] /* every role */ CrewPositions roles = CrewPositions.Quartermaster | CrewPositions.Pilot | CrewPositions.Steward) { } }"));

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Theory]
    [InlineData(
        "a default value that fits stays after its name",
        "public class C { public void Run(E two = E.R | E.W, E three = E.R | E.W | E.X) { } }",
        "public class C\n{\n    public void Run(\n        E two = E.R | E.W,\n        E three = E.R | E.W | E.X) { }\n}\n")]
    [InlineData(
        "a name and default that fit below a long type go there together",
        "public class C { public void Run(IReadOnlyDictionary<CustomerStateDefinitionKey, CustomerStateDefinitionValue> states = null) { } }",
        "public class C\n{\n    public void Run(\n        IReadOnlyDictionary<\n            CustomerStateDefinitionKey,\n            CustomerStateDefinitionValue>\n                states = null) { }\n}\n")]
    [InlineData(
        "a default value with a comment inside keeps its one line",
        "public class C { public void Run(CrewPositions roles = CrewPositions.Quartermaster /* all */ | CrewPositions.Pilot | CrewPositions.Steward) { } }",
        "public class C\n{\n    public void Run(\n        CrewPositions roles = CrewPositions.Quartermaster /* all */ | CrewPositions.Pilot | CrewPositions.Steward) { }\n}\n")]
    public void A_Default_Value_Keeps_Its_Line_Where_It_Did(
        string because,
        string source,
        string expected)
        => Assert
            .True(
                expected == Render(source),
                because);

    // Flat-island parity (2026-12-13): a default value too long for its line goes after `=`
    // on the next line, laid out as an initialized declaration's value is.
    [Fact]
    public void A_Default_Value_Too_Long_For_Its_Line_Goes_Below_After_Its_Equals()
        => Assert
            .Equal(
                "public class C\n{\n    public void Run(\n        MigrationGreenhouseLeaseRenewalAt greenhouseLeaseRenewalAt\n            = MigrationGreenhouseLeaseRenewalAt.Immediately) { }\n}\n",
                Render(
                    "public class C { public void Run(MigrationGreenhouseLeaseRenewalAt greenhouseLeaseRenewalAt = MigrationGreenhouseLeaseRenewalAt.Immediately) { } }"));

    [Fact]
    public void A_Long_Default_Value_Chops_As_A_Declarations_Value_Does()
        => Assert
            .Equal(
                "public class C\n{\n    public void Run(\n        CrewPositions roles\n            = CrewPositions.Quartermaster\n                | CrewPositions.Pilot\n                | CrewPositions.Steward) { }\n}\n",
                Render(
                    "public class C { public void Run(CrewPositions roles = CrewPositions.Quartermaster | CrewPositions.Pilot | CrewPositions.Steward) { } }"));

    [Fact]
    public void A_Name_Below_Its_Type_Takes_A_Default_Too_Long_For_Its_Line_One_Level_Deeper()
    {
        // The type and name do not fit one line, nor the name and its default the next: the
        // name still goes below the type, its default below it, one level deeper (her ruling
        // 2026-12-13). Until then the type and name stayed on one line past 80.
        Assert
            .Contains(
                "    public void Measure(\n        OrchardHarvestPredictionCompositeKind\n            expectedOrchardHarvestPredictionKind\n                = OrchardHarvestPredictionCompositeKind.Real)",
                Render(
                    "public class C { public void Measure(OrchardHarvestPredictionCompositeKind expectedOrchardHarvestPredictionKind = OrchardHarvestPredictionCompositeKind.Real) { } }"));
    }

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

    [Fact]
    public void Comment_Before_The_Arrow_Is_Rendered_Once()
        => Assert
            .Equal(
                "public class C\n{\n    public int Foo(\n        int x)\n        // note\n        => x;\n}\n",
                Render(
                    "public class C { public int Foo(int x) // note\n=> x; }"));

    [Fact]
    public void Comment_In_A_Record_Primary_Constructor_Stays_Above_Its_Parameter()
        => Assert
            .Equal(
                "public record struct R(\n    // note\n    string A,\n    int B);\n",
                Render(
                    "public record struct R(\n\n    // note\n    string A,\n    int B);"));

    [Theory]
    [InlineData(
        "public class C { public void Foo(\n// note\nint x, int y) { } }",
        "public class C\n{\n    public void Foo(\n        // note\n        int x,\n        int y) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo(int x, // note\nint y) { } }",
        "public class C\n{\n    public void Foo(\n        int x, // note\n        int y) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo(int x, int y // note\n) { } }",
        "public class C\n{\n    public void Foo(\n        int x,\n        int y // note\n        ) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo( // note\nint x, int y) { } }",
        "public class C\n{\n    public void Foo( // note\n        int x,\n        int y) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo(int x, int y\n// note\n) { } }",
        "public class C\n{\n    public void Foo(\n        int x,\n        int y\n        // note\n        ) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo(int x, /* y: */ int y) { } }",
        "public class C\n{\n    public void Foo(\n        int x,\n        /* y: */ int y) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo(int x /* x */, int y) { } }",
        "public class C\n{\n    public void Foo(\n        int x, /* x */\n        int y) { }\n}\n")]
    [InlineData(
        "public class C { public void Foo([A] // note\nint x, int y) { } }",
        "public class C\n{\n    public void Foo(\n        [A] // note\n        int x,\n        int y) { }\n}\n")]
    public void Comment_Stays_In_Place(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                Render(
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
    public void Line_Comment_After_Close_Paren_Puts_An_Empty_Body_On_Its_Own_Lines()
        => Assert
            .Equal(
                "public class C\n{\n    public void Foo() // note\n    {\n    }\n}\n",
                Render(
                    "public class C { public void Foo() // note\n{ } }"));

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
