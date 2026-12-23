using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// The 80-column escape of every atom join (spec § 2, § 3): an atom or a pair kept beside the
/// operator before it stays there while its line fits in 80 columns, and past it the construct
/// takes the layout it has with a value of parts.
/// </summary>
public class AtomJoinTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Comment_After_The_Operator_Keeps_The_Atom_Beside_It()
    {
        // The comment's width is not the line's to judge: the value stays where it was
        // written, as it always has (spec § 3).
        Assert.Contains(
            "                Note = /* why */ Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n",
            Render(
                "public class C { public void M() { Order o = new() { Id = 1, Note = /* why */ Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA }; } }"));
    }

    [Fact]
    public void A_Using_Declaration_Below_A_Long_Type_Keeps_Its_Atom_Beside_The_Name()
    {
        // The name goes below a type too long for its line (spec § 6); there the value stays
        // beside it while that line fits, and splits one level deeper past it.
        Assert.Contains(
            "        using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext>\n            benchmarkRunner = Create();\n\n        using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext>\n            benchmarkRunner2\n                = CreateTheBenchmarkRunnerForTheGerminationContextAAAAAAAAAA();\n",
            Render(
                "public class C { public void M() { using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext> benchmarkRunner = Create(); using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext> benchmarkRunner2 = CreateTheBenchmarkRunnerForTheGerminationContextAAAAAAAAAA(); } }"));
    }

    [Theory]
    [InlineData(
        "an initializer member stays beside its operator at 80 columns",
        "public class C { public void M() { Order o = new() { Id = 1, Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA }; } }",
        "public class C\n{\n    public void M()\n    {\n        Order o\n            = new()\n            {\n                Id = 1,\n                Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n            };\n    }\n}\n")]
    [InlineData(
        "an initializer member splits after its operator at 81 columns",
        "public class C { public void M() { Order o = new() { Id = 1, Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA }; } }",
        "public class C\n{\n    public void M()\n    {\n        Order o\n            = new()\n            {\n                Id = 1,\n                Reference\n                    = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n            };\n    }\n}\n")]
    [InlineData(
        "an anonymous object member stays beside its operator at 80 columns",
        "public class C { public void M() { var o = new { Id = 1, Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA }; } }",
        "public class C\n{\n    public void M()\n    {\n        var o\n            = new\n            {\n                Id = 1,\n                Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n            };\n    }\n}\n")]
    [InlineData(
        "an anonymous object member splits after its operator at 81 columns",
        "public class C { public void M() { var o = new { Id = 1, Reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA }; } }",
        "public class C\n{\n    public void M()\n    {\n        var o\n            = new\n            {\n                Id = 1,\n                Reference\n                    = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n            };\n    }\n}\n")]
    [InlineData(
        "an enum member stays beside its operator at 80 columns",
        "public enum Status { Pending = 0, Waiting = Limits.MaxAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA, }",
        "public enum Status\n{\n    Pending = 0,\n    Waiting = Limits.MaxAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n}\n")]
    [InlineData(
        "an enum member splits after its operator at 81 columns",
        "public enum Status { Pending = 0, Waiting = Limits.MaxAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA, }",
        "public enum Status\n{\n    Pending = 0,\n    Waiting\n        = Limits.MaxAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,\n}\n")]
    [InlineData(
        "a parameter default stays beside its operator at 80 columns",
        "public class C { public void M(int retries = 3, string reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA) { } }",
        "public class C\n{\n    public void M(\n        int retries = 3,\n        string reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA) { }\n}\n")]
    [InlineData(
        "a parameter default splits after its operator at 81 columns",
        "public class C { public void M(int retries = 3, string reference = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA) { } }",
        "public class C\n{\n    public void M(\n        int retries = 3,\n        string reference\n            = Defaults.RefAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA) { }\n}\n")]
    [InlineData(
        "a using declaration stays beside its operator at 80 columns",
        "public class C { public void M() { using var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA(); } }",
        "public class C\n{\n    public void M()\n    {\n        using var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();\n    }\n}\n")]
    [InlineData(
        "a using declaration splits after its operator at 81 columns",
        "public class C { public void M() { using var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA(); } }",
        "public class C\n{\n    public void M()\n    {\n        using var stream\n            = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();\n    }\n}\n")]
    [InlineData(
        "a using header stays beside its operator at 80 columns",
        "public class C { public void M() { using (var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA()) { } } }",
        "public class C\n{\n    public void M()\n    {\n        using (var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA())\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a using header splits after its operator at 81 columns",
        "public class C { public void M() { using (var stream = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA()) { } } }",
        "public class C\n{\n    public void M()\n    {\n        using (var stream\n            = OpenAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA())\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header declaration stays beside its operator at 80 columns",
        "public class C { public void M() { for (var index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (var index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n             index < 10;\n             index++)\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header declaration past 80 columns moves its clauses in, the atom whole",
        "public class C { public void M() { for (var index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (\n            var index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n            index < 10;\n            index++)\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header declaration splits after its operator where moved in it passes 80 columns",
        "public class C { public void M() { for (var index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (var index\n                 = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n             index < 10;\n             index++)\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header assignment stays beside its operator at 80 columns",
        "public class C { public void M() { for (index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n             index < 10;\n             index++)\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header assignment past 80 columns moves its clauses in, the atom whole",
        "public class C { public void M() { for (index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (\n            index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n            index < 10;\n            index++)\n        {\n        }\n    }\n}\n")]
    [InlineData(
        "a for header assignment splits after its operator where moved in it passes 80 columns",
        "public class C { public void M() { for (index = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA; index < 10; index++) { } } }",
        "public class C\n{\n    public void M()\n    {\n        for (index\n                 = startAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;\n             index < 10;\n             index++)\n        {\n        }\n    }\n}\n")]
    public void An_Atom_Beside_Its_Operator_Splits_After_It_Past_80_Columns(
        string because,
        string source,
        string expected)
    {
        _
            = because;

        Assert.Equal(
            expected,
            Render(source));
    }

    private string Render(
        string source)
        => _renderer.Render(
            CSharpDocBuilder.BuildFromSource(source));
}
