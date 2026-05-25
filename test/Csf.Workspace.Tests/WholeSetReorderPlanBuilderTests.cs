using Csf.Workspace;
using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class WholeSetReorderPlanBuilderTests
{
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
            ProjectReferencePaths: [],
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
}
