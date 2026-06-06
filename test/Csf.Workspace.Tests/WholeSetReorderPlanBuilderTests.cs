using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class WholeSetReorderPlanBuilderTests
{
    // A type with two OVERLOADED constructors whose independent alphabetical
    // parameter reorders make an existing call site ambiguous (CS0121) — the
    // DaemonServer shape. Both ctors carry trailing optionals beyond position 3,
    // so neither wins the "fewer defaulted optionals" tie-break and the 3-arg
    // call genuinely binds to both after the reorder. A SEPARATE non-overloaded
    // method `Solo` in the same set must still reorder (no over-conservatism).
    private const string OverloadedCtorAmbiguityFixture
        = """
        using System;
        class Server
        {
            // 3 required + trailing optionals. Required group already alphabetical
            // (apex < mid < zenith) ⇒ this ctor does not reorder.
            public Server(long apex, string mid, string zenith, int opt1 = 0, long opt2 = 0L) { }

            // 2 required + optional `num`/`dbl` + optional `between`. The optional
            // group alphabetises `between` into slot 2 (right after `mid`), giving a
            // (long, string, string) callable prefix that collides with the first
            // ctor ⇒ `new Server(1L, "x", "y")` becomes CS0121.
            public Server(long apex, string mid, int num = 0, double dbl = 0.0, string between = "") { }

            void Use() { new Server(1L, "x", "y"); }
        }

        class Caller
        {
            // Unique name ⇒ no overload ⇒ safe to reorder (zed → alpha).
            public void Solo(int zed, int alpha) { }

            void Use() { Solo(1, 2); }
        }
        """;

    [Fact]
    public void Build_Drops_A_Family_Blocked_In_Any_Tfm()
    {
        // `M` is reorderable and safe under net8.0 but used via `nameof` under
        // net9.0. The intersection drops it from BOTH compilations.
        var net8
            = ProjectCompilationOf(
                "net8.0",
                "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var net9
            = ProjectCompilationOf(
                "net9.0",
                "class C { void M(int b, int a) { } string Use() => nameof(M); }");

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    net8,
                    net9
                ],
                []);

        Assert.True(
            wholeSetReorderPlan
                .IsEmpty);
    }

    private static ProjectCompilation ProjectCompilationOf(
        string moniker,
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: $"/repo/{moniker}.cs");

        return ProjectCompilationFactory.Of(
            FileSetCompilation.Create(
                [
                    syntaxTree
                ]),
            $"/repo/Test.{moniker}.csproj",
            new TargetFramework(
                moniker));
    }

    [Fact]
    public void Build_Drops_Family_When_Declaring_Project_Is_Degraded()
    {
        // `M(int b, int a)` is a reorder candidate (b→a alphabetical reorder).
        // When the project is Sound the family is kept; when Degraded it is pruned.
        const string source
            = "class C { void M(int b, int a) { } void Use() { M(1, 2); } }";

        const string assemblyName
            = "App";

        const string projectFilePath
            = "/repo/App.csproj";

        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: "/repo/App.cs");

        // Build the compilation with a specific assembly name so the helper can
        // map assemblyName → projectFilePath when building DeclaringProjectPathByFamilyKey.
        var cSharpCompilation
            = CSharpCompilation.Create(
                assemblyName,
                [
                    syntaxTree
                ],
                FileSetCompilation
                    .Create(
                        [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var projectCompilation
            = ProjectCompilationFactory.Of(
                cSharpCompilation,
                projectFilePath,
                new TargetFramework(
                    "net9.0"));

        var soundOutcome
            = SoundOutcome(
                projectFilePath);

        var degradedOutcome
            = DegradedOutcome(
                projectFilePath);

        var planWhenSound
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation
                ],
                [
                    soundOutcome
                ]);

        var planWhenDegraded
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation
                ],
                [
                    degradedOutcome
                ]);

        Assert.False(
            planWhenSound
                .IsEmpty,
            "Sound project: family should be kept");

        Assert.True(
            planWhenDegraded
                .IsEmpty,
            "Degraded project: family should be dropped");
    }

    private static ProjectLoadOutcome SoundOutcome(
        string projectFilePath)
        => new(
            Project(
                projectFilePath),
            ProjectSoundness.Sound,
            Detail: null);

    private static ProjectFile Project(
        string projectFilePath)
        => new(
            CompileFiles: [],
            ConditionalDefineConstants: [],
            DefineConstants: [],
            ImplicitUsingsEnabled: false,
            InternalsVisibleToAssemblies: [],
            LangVersion: null,
            NullableContextOptions: NullableContextOptions.Disable,
            ProjectFilePath: projectFilePath,
            ProjectReferences: [],
            TargetFrameworks: []);

    private static ProjectLoadOutcome DegradedOutcome(
        string projectFilePath)
        => new(
            Project(
                projectFilePath),
            ProjectSoundness.Degraded,
            Detail: "test");

    [Fact]
    public void Build_Drops_Family_When_Its_Assembly_Name_Is_Ambiguous_Across_Projects()
    {
        // Two DISTINCT projects (A, B) share assembly name "Shared"; project C has a unique
        // assembly name and is Degraded. The partial workspace (C Degraded) means the all-Sound
        // fast-path is skipped and the prune+ambiguity gate runs. Because "Shared" is ambiguous
        // (A and B both claim it), the declaring project cannot be resolved → family is dropped.
        // C being Degraded is required to reach this code path: an all-Sound workspace would
        // return early before the ambiguity check.
        const string sharedAssemblyName
            = "Shared";

        const string source
            = "class C { void M(int b, int a) { } void Use() { M(1, 2); } }";

        const string projectFilePathA
            = "/repo/A.csproj";

        const string projectFilePathB
            = "/repo/B.csproj";

        const string projectFilePathC
            = "/repo/C.csproj";

        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: "/repo/Shared.cs");

        var sharedCompilation
            = CSharpCompilation.Create(
                sharedAssemblyName,
                [
                    syntaxTree
                ],
                FileSetCompilation
                    .Create(
                        [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var cCompilation
            = CSharpCompilation.Create(
                "C",
                [],
                FileSetCompilation
                    .Create(
                        [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var projectCompilationA
            = ProjectCompilationFactory.Of(
                sharedCompilation,
                projectFilePathA,
                new TargetFramework(
                    "net9.0"));

        var projectCompilationB
            = ProjectCompilationFactory.Of(
                sharedCompilation,
                projectFilePathB,
                new TargetFramework(
                    "net9.0"));

        var projectCompilationC
            = ProjectCompilationFactory.Of(
                cCompilation,
                projectFilePathC,
                new TargetFramework(
                    "net9.0"));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilationA,
                    projectCompilationB,
                    projectCompilationC
                ],
                [
                    SoundOutcome(
                        projectFilePathA),
                    SoundOutcome(
                        projectFilePathB),
                    DegradedOutcome(
                        projectFilePathC)
                ]);

        Assert.True(
            wholeSetReorderPlan
                .IsEmpty,
            "Ambiguous assembly name on partial workspace: family should be dropped");
    }

    [Fact]
    public void Build_Keeps_A_Family_Safe_In_The_Only_Tfm()
    {
        var projectCompilation
            = ProjectCompilationOf(
                "net9.0",
                "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation
                ],
                []);

        Assert.False(
            wholeSetReorderPlan
                .IsEmpty);

        Assert.Equal(
            1,
            wholeSetReorderPlan
                .Count);
    }

    [Fact]
    public void Build_Keeps_An_Ambiguous_Assembly_Family_When_The_Workspace_Is_Fully_Sound()
    {
        // Same A/B "Shared" setup as the ambiguity test above, but here BOTH projects are Sound
        // and no Degraded project is present. The all-Sound fast-path fires before the
        // ambiguity check, returning the plan unchanged — so the family is KEPT.
        const string sharedAssemblyName
            = "Shared";

        const string source
            = "class C { void M(int b, int a) { } void Use() { M(1, 2); } }";

        const string projectFilePathA
            = "/repo/A.csproj";

        const string projectFilePathB
            = "/repo/B.csproj";

        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: "/repo/Shared.cs");

        var cSharpCompilation
            = CSharpCompilation.Create(
                sharedAssemblyName,
                [
                    syntaxTree
                ],
                FileSetCompilation
                    .Create(
                        [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var projectCompilationA
            = ProjectCompilationFactory.Of(
                cSharpCompilation,
                projectFilePathA,
                new TargetFramework(
                    "net9.0"));

        var projectCompilationB
            = ProjectCompilationFactory.Of(
                cSharpCompilation,
                projectFilePathB,
                new TargetFramework(
                    "net9.0"));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilationA,
                    projectCompilationB
                ],
                [
                    SoundOutcome(
                        projectFilePathA),
                    SoundOutcome(
                        projectFilePathB)
                ]);

        Assert.False(
            wholeSetReorderPlan
                .IsEmpty,
            "All-Sound workspace: fast-path fires and keeps the ambiguous family");
    }

    [Fact]
    public void Build_Skips_An_Overloaded_Family_Whose_Reorder_Would_Become_Ambiguous()
    {
        // The reorder gate detects that floating `string between` up next to
        // `string mid` gives the second `Server` ctor a (long, string, string)
        // prefix shared with the first ctor, so a 3-arg `new Server(1L, "x", "y")`
        // would bind to both (CS0121). That family is dropped, while the
        // non-overloaded `Caller.Solo` is kept and reordered.
        var wholeSetReorderPlan
            = BuildPlanFor(
                OverloadedCtorAmbiguityFixture);

        Assert.DoesNotContain(
            wholeSetReorderPlan
                .FamilyKeys,
            familyKey => familyKey.Contains("Server.#ctor", StringComparison.Ordinal));

        Assert.Contains(
            wholeSetReorderPlan
                .FamilyKeys,
            familyKey => familyKey.Contains("Caller.Solo", StringComparison.Ordinal));
    }

    private static WholeSetReorderPlan BuildPlanFor(
        string source)
        => WholeSetReorderPlanBuilder.Build([CompilationOf(source)], []);

    private static ProjectCompilation CompilationOf(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: "/repo/Fixture.cs");

        return ProjectCompilationFactory.Of(
            FileSetCompilation.Create(
                [
                    syntaxTree
                ]),
            "/repo/Fixture.net9.0.csproj",
            new TargetFramework(
                "net9.0"));
    }

    [Fact]
    public void Build_Still_Reorders_A_Non_Overloaded_Method_While_Skipping_The_Ambiguous_Overload()
    {
        // End-to-end proof: apply the plan to the file set. The overloaded ctor
        // keeps its parameter order (no CS0121), the non-overloaded method is
        // reordered, and the whole rewritten file compiles.
        var rewritten
            = ApplyPlanAndRewrite(
                OverloadedCtorAmbiguityFixture);

        // The ambiguous ctor declaration is left exactly as written.
        Assert.Contains(
            """public Server(long apex, string mid, int num = 0, double dbl = 0.0, string between = "")""",
            rewritten);

        // The non-overloaded method IS reordered (alpha before zed) and its call site permuted.
        Assert.Contains(
            "public void Solo(int alpha, int zed)",
            rewritten);

        Assert.Contains(
            "Solo(2, 1)",
            rewritten);

        AssertCompiles(
            rewritten);
    }

    private static string ApplyPlanAndRewrite(
        string source)
    {
        var projectCompilation
            = CompilationOf(
                source);

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation
                ],
                []);

        WorkspaceModel workspaceModel
            = new(
                [
                    projectCompilation
                ],
                FormattingScope: [
                    "/repo/Fixture.cs"
                ],
                Universe: [
                    "/repo/Fixture.cs"
                ]);

        var rewrites
            = ReorderEditExtractor.Extract(
                wholeSetReorderPlan,
                workspaceModel);

        return rewrites
            .TryGetValue(
                "/repo/Fixture.cs",
                out var rewritten)
            ? rewritten
            : source;
    }

    private static void AssertCompiles(
        string source)
    {
        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source)
                ]);

        var errors
            = cSharpCompilation
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToList();

        Assert.True(
            errors.Count == 0,
            "rewritten code must compile; errors: " + string.Join("; ", errors.Select(diagnostic => diagnostic.ToString())));
    }
}
