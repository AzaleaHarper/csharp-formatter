using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class WholeSetReorderPlanBuilderTests
{
    // Two overloaded constructors whose independent alphabetical reorders make an existing call
    // ambiguous (CS0121). Both carry trailing optionals beyond position 3, so neither wins the
    // "fewer defaulted optionals" tie-break and the 3-argument call binds to both. The
    // non-overloaded `Solo` in the same set must still reorder, so the guard is not
    // over-conservative.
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
    public void Build_Blocks_A_Family_Named_By_An_Unresolvable_Reference()
    {
        // The declaring compilation is healthy, but a second compilation references the candidate
        // through a base type it cannot resolve (a missing metadata reference, as before a NuGet
        // restore). The call binds to an empty answer and cannot block by symbol, so the name-level
        // block must carry the family key back and drop it; otherwise the declaration reorders
        // while this caller stays stale.
        var lib
            = ProjectCompilationOf(
                "lib",
                """
                public class Repo
                {
                    protected void GetPaged(int zed, int alpha) { }
                    void Use() { GetPaged(1, 2); }
                }
                """);

        // `Missing` is undefined here, so `Derived`'s base chain is broken and `GetPaged(…)`
        // resolves to nothing, yet it clearly names the family.
        var app
            = ProjectCompilationOf(
                "app",
                """
                public class Derived : Missing
                {
                    void Caller() { GetPaged(1, 2); }
                }
                """);

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    lib,
                    app,
                ],
                []);

        Assert.True(
            wholeSetReorderPlan.IsEmpty);
    }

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
                    net9,
                ],
                []);

        Assert.True(
            wholeSetReorderPlan.IsEmpty);
    }

    [Fact]
    public void Build_Drops_A_Family_Fused_By_An_Implementation_In_Another_Project()
    {
        // Cross-project fusion: the reorderable interface lives in Lib, and a class in App
        // implements it and a same-signature interface of App's own through one method. Only App's
        // compilation sees the fusion, so the cross-compilation block must carry it back and drop
        // Lib's family.
        const string libSource
            = """
            public class Identity { }
            public interface ICustomerEmailSender
            {
                void SendNotification(Identity identity, string email);
            }
            """;

        const string appSource
            = """
            public interface INotificationSender
            {
                void SendNotification(Identity identity, string replacedEmail);
            }
            public class CustomerEmailSender : INotificationSender, ICustomerEmailSender
            {
                public void SendNotification(Identity identity, string replacedEmail) { }
            }
            """;

        var libCompilation
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References
                    .Append(
                        libCompilation.ToMetadataReference()),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    ProjectCompilationFactory.Of(
                        libCompilation,
                        "/repo/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                    ProjectCompilationFactory.Of(
                        appCompilation,
                        "/repo/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                []);

        Assert.True(
            wholeSetReorderPlan.IsEmpty,
            "the fused family must be blocked across projects");
    }

    [Fact]
    public void Build_Drops_A_Family_Whose_Excluded_Member_Lives_In_Another_Project()
    {
        // The virtual root is a candidate in Lib; the override in App carries [Theory]/[InlineData]
        // (a positional data contract) and is excluded, so App has no local candidate of its own.
        // App must still contribute the cross-compilation key: otherwise Lib reorders the family,
        // App's override is rewritten through the family-key hit, and the InlineData rows silently
        // re-pair with the wrong parameters.
        const string libSource
            = """
            public class Checks
            {
                public virtual void Check(string zebra, int apple) { }
            }
            """;

        const string appSource
            = """
            public class ChecksTests : Checks
            {
                [Xunit.Theory]
                [Xunit.InlineData("x", 1)]
                public override void Check(string zebra, int apple) { }
            }
            """;

        var libCompilation
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References
                    .Append(
                        libCompilation.ToMetadataReference()),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    ProjectCompilationFactory.Of(
                        libCompilation,
                        "/repo/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                    ProjectCompilationFactory.Of(
                        appCompilation,
                        "/repo/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                []);

        Assert.True(
            wholeSetReorderPlan.IsEmpty,
            "the per-member exclusion must block the family across projects");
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

        // A specific assembly name lets the helper map it to a project file path for
        // DeclaringProjectPathByFamilyKey.
        var cSharpCompilation
            = CSharpCompilation.Create(
                assemblyName,
                [
                    syntaxTree,
                ],
                FileSetCompilation.Create(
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
                    projectCompilation,
                ],
                [
                    soundOutcome,
                ]);

        var planWhenDegraded
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation,
                ],
                [
                    degradedOutcome,
                ]);

        Assert.False(
            planWhenSound.IsEmpty,
            "Sound project: family should be kept");

        Assert.True(
            planWhenDegraded.IsEmpty,
            "Degraded project: family should be dropped");
    }

    [Fact]
    public void Build_Drops_Family_When_Its_Assembly_Name_Is_Ambiguous_Across_Projects()
    {
        // Two distinct projects (A, B) share assembly name "Shared", so the declaring project
        // cannot be resolved and the family is dropped. C is Degraded only to skip the all-Sound
        // early return, which comes before the ambiguity check.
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
                    syntaxTree,
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var cCompilation
            = CSharpCompilation.Create(
                "C",
                [],
                FileSetCompilation.Create(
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
                    projectCompilationC,
                ],
                [
                    SoundOutcome(
                        projectFilePathA),
                    SoundOutcome(
                        projectFilePathB),
                    DegradedOutcome(
                        projectFilePathC),
                ]);

        Assert.True(
            wholeSetReorderPlan.IsEmpty,
            "Ambiguous assembly name on partial workspace: family should be dropped");
    }

    private static ProjectLoadOutcome DegradedOutcome(
        string projectFilePath)
        => new(
            Project(
                projectFilePath),
            ProjectSoundness.Degraded,
            Detail: "test");

    [Fact]
    public void Build_Keeps_A_Cross_Project_Family_With_A_Plain_Override()
    {
        // In-set project references are CompilationReferences, so App resolves Lib's virtual root
        // in source and the plain override stays a local candidate in App, contributing no
        // unrewritable key; both declarations share the root's permutation. Were the loader to
        // switch to PE/emitted references, the override would stop being a candidate and the family
        // would be cross-blocked: this test fails loudly instead of every cross-project family
        // silently going inert.
        const string libSource
            = """
            public class Checks
            {
                public virtual void Check(string zebra, int apple) { }
            }
            """;

        const string appSource
            = """
            public class ChecksTests : Checks
            {
                public override void Check(string zebra, int apple) { }
            }
            """;

        var libCompilation
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References
                    .Append(
                        libCompilation.ToMetadataReference()),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    ProjectCompilationFactory.Of(
                        libCompilation,
                        "/repo/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                    ProjectCompilationFactory.Of(
                        appCompilation,
                        "/repo/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                []);

        Assert.False(
            wholeSetReorderPlan.IsEmpty,
            "a plain unexcluded cross-project override must not block its family");

        // Both declarations resolve to the root's permutation: Check(zebra, apple)
        // alphabetises to (apple, zebra) — zebra 0→1, apple 1→0.
        int[] expectedPermutation
            =
            [
                1,
                0,
            ];

        var virtualRoot
            = libCompilation
                .GetTypeByMetadataName(
                    "Checks")!
                .GetMembers(
                    "Check")
                .OfType<IMethodSymbol>()
                .Single();

        var plainOverride
            = appCompilation
                .GetTypeByMetadataName(
                    "ChecksTests")!
                .GetMembers(
                    "Check")
                .OfType<IMethodSymbol>()
                .Single();

        Assert.Equal(
            expectedPermutation,
            wholeSetReorderPlan
                .PermutationFor(
                    virtualRoot));

        Assert.Equal(
            expectedPermutation,
            wholeSetReorderPlan
                .PermutationFor(
                    plainOverride));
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
                    projectCompilation,
                ],
                []);

        Assert.False(
            wholeSetReorderPlan.IsEmpty);

        Assert.Equal(
            1,
            wholeSetReorderPlan.Count);
    }

    [Fact]
    public void Build_Keeps_A_Family_When_The_Unresolved_Name_Is_Unrelated()
    {
        // Negative control for the name-level block: the broken compilation's unresolved call names
        // a different method, so the healthy family still reorders.
        var lib
            = ProjectCompilationOf(
                "lib2",
                """
                public class Repo
                {
                    protected void GetPaged(int zed, int alpha) { }
                    void Use() { GetPaged(1, 2); }
                }
                """);

        var app
            = ProjectCompilationOf(
                "app2",
                """
                public class Derived : Missing
                {
                    void Caller() { SomethingElse(1, 2); }
                }
                """);

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    lib,
                    app,
                ],
                []);

        Assert.False(
            wholeSetReorderPlan.IsEmpty);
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
                    syntaxTree,
                ]),
            $"/repo/Test.{moniker}.csproj",
            new TargetFramework(
                moniker));
    }

    [Fact]
    public void Build_Keeps_A_Generic_Overload_Whose_Reorder_Stays_Unambiguous()
    {
        // The position-aware comparison must not treat every generic overload pair as colliding:
        // (string apple, T zebra) against a sibling (int count, T value) differs at position 0.
        const string source
            = """
            class Mixer
            {
                // count < value ⇒ already alphabetical ⇒ not a candidate.
                public void Mix<T>(int count, T value) { }

                // zebra > apple ⇒ reorders to (string apple, T zebra) — no
                // collision or shared prefix with the sibling.
                public void Mix<T>(T zebra, string apple) { }

                void Use() { Mix(1, 2.0); Mix(3.0, "s"); }
            }
            """;

        var wholeSetReorderPlan
            = BuildPlanFor(
                source);

        Assert.Contains(
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Mixer.Mix",
                    StringComparison.Ordinal));
    }

    [Fact]
    public void Build_Keeps_An_Ambiguous_Assembly_Family_When_The_Workspace_Is_Fully_Sound()
    {
        // The ambiguity test's A/B "Shared" setup with every project Sound: the all-Sound fast path
        // returns before the ambiguity check, so the family is kept.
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
                    syntaxTree,
                ],
                FileSetCompilation.Create(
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
                    projectCompilationB,
                ],
                [
                    SoundOutcome(
                        projectFilePathA),
                    SoundOutcome(
                        projectFilePathB),
                ]);

        Assert.False(
            wholeSetReorderPlan.IsEmpty,
            "All-Sound workspace: fast-path fires and keeps the ambiguous family");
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
            LangVersions: new Dictionary<TargetFramework, string>(),
            NullableContextOptions: NullableContextOptions.Disable,
            ProjectFilePath: projectFilePath,
            ProjectReferences: [],
            TargetFrameworks: []);

    [Fact]
    public void Build_Rewrites_Explicit_Parameter_Crefs_For_A_Reordered_Family()
    {
        // `<see cref="M(int, string)"/>` lives in structured trivia. A cref left with the old
        // parameter list after the declaration reorders is CS1574, a build break under
        // TreatWarningsAsErrors with doc generation on, so crefs are rewritten with call sites:
        // bare-name, qualified and indexer forms.
        const string source
            = """
            class Docs
            {
                /// <summary>
                /// Pairs with <see cref="Emit(int, string)"/> and
                /// <see cref="Docs.Emit(int, string)"/> via <see cref="this[int, string]"/>.
                /// </summary>
                public void Other() { }

                public void Emit(int zebra, string apple) { }

                public int this[int zebra, string apple] => 0;

                void Use() { Emit(1, "x"); _ = this[1, "x"]; }
            }
            """;

        var rewritten
            = ApplyPlanAndRewrite(
                source);

        Assert.Contains(
            "public void Emit(string apple, int zebra)",
            rewritten);

        Assert.Contains(
            "cref=\"Emit(string, int)\"",
            rewritten);

        Assert.Contains(
            "cref=\"Docs.Emit(string, int)\"",
            rewritten);

        Assert.Contains(
            "cref=\"this[string, int]\"",
            rewritten);
    }

    [Fact]
    public void Build_Skips_A_Generic_Overload_Collision_When_The_Call_Sites_Live_In_Another_Project()
    {
        // The opt-in PlanVerifier backstops a collision in the same compilation, but a caller in
        // another project never sees it. The guard is declaration-side, so it must block the family
        // with no local call site at all.
        const string libSource
            = """
            public class Buffer
            {
                public void Fill<T>(int count, T value) { }

                public void Fill<T>(T value, int count) { }
            }
            """;

        const string appSource
            = """
            public class User
            {
                void Use(Buffer buffer) { buffer.Fill(1, "x"); buffer.Fill("x", 1); }
            }
            """;

        var libCompilation
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App.cs"),
                ],
                FileSetCompilation.Create(
                    [])
                    .References
                    .Append(
                        libCompilation.ToMetadataReference()),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    ProjectCompilationFactory.Of(
                        libCompilation,
                        "/repo/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                    ProjectCompilationFactory.Of(
                        appCompilation,
                        "/repo/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ],
                []);

        Assert.DoesNotContain(
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Buffer.Fill",
                    StringComparison.Ordinal));
    }

    [Fact]
    public void Build_Skips_A_Generic_Overload_Whose_Reorder_Collides_With_Its_Sibling()
    {
        // Two generic methods declare different type-parameter symbols, so a symbol-identity
        // comparison treats `Fill<T>(T, int)` and `Fill<T>(int, T)` as unrelated. The compiler
        // compares signatures by type-parameter position: reordering the second to (int count, T
        // value) collides with the first, CS0111.
        const string source
            = """
            class Buffer
            {
                // count < value ⇒ already alphabetical ⇒ not a candidate.
                public void Fill<T>(int count, T value) { }

                // value > count ⇒ reorders to (int count, T value) — the sibling's
                // exact signature under type-parameter-position identity ⇒ CS0111.
                public void Fill<T>(T value, int count) { }

                void Use() { Fill(1, "x"); Fill("x", 1); }
            }
            """;

        var wholeSetReorderPlan
            = BuildPlanFor(
                source);

        Assert.DoesNotContain(
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Buffer.Fill",
                    StringComparison.Ordinal));
    }

    [Fact]
    public void Build_Skips_A_Generic_Overloaded_Family_Whose_Reorder_Shares_An_Optional_Prefix()
    {
        // Alphabetising the second overload's optional group floats `between` into slot 2, giving
        // it a (T, string, string) callable prefix identical to the first overload's under
        // type-parameter-position identity: `Send(1L, "x", "y")` becomes CS0121.
        const string source
            = """
            class Sender
            {
                // Required group (apex < mid < zenith) and optional group
                // (opt1 < opt2) both alphabetical ⇒ not a candidate.
                public void Send<T>(T apex, string mid, string zenith, int opt1 = 0, long opt2 = 0L) { }

                // Optional group alphabetises `between` into slot 2 ⇒ shared
                // (T, string, string) prefix with the sibling ⇒ CS0121.
                public void Send<T>(T apex, string mid, int num = 0, double dbl = 0.0, string between = "") { }

                void Use() { Send(1L, "x", "y"); }
            }
            """;

        var wholeSetReorderPlan
            = BuildPlanFor(
                source);

        Assert.DoesNotContain(
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Sender.Send",
                    StringComparison.Ordinal));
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
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Server.#ctor",
                    StringComparison.Ordinal));

        Assert.Contains(
            wholeSetReorderPlan.FamilyKeys,
            familyKey => familyKey
                .Contains(
                    "Caller.Solo",
                    StringComparison.Ordinal));
    }

    private static WholeSetReorderPlan BuildPlanFor(
        string source)
        => WholeSetReorderPlanBuilder.Build(
            [
                CompilationOf(
                    source),
            ],
            []);

    [Fact]
    public void Build_Still_Reorders_A_Non_Overloaded_Method_While_Skipping_The_Ambiguous_Overload()
    {
        // End-to-end proof: apply the plan to the file set. The overloaded ctor
        // keeps its parameter order (no CS0121), the non-overloaded method is
        // reordered, and the whole rewritten file compiles.
        var rewritten
            = ApplyPlanAndRewrite(
                OverloadedCtorAmbiguityFixture);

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
                    projectCompilation,
                ],
                []);

        WorkspaceModel workspaceModel
            = new(
                [
                    projectCompilation,
                ],
                FormattingScope: [
                    "/repo/Fixture.cs",
                ],
                Universe: [
                    "/repo/Fixture.cs",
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
                    syntaxTree,
                ]),
            "/repo/Fixture.net9.0.csproj",
            new TargetFramework(
                "net9.0"));
    }

    private static void AssertCompiles(
        string source)
    {
        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    CSharpSyntaxTree.ParseText(
                        source),
                ]);

        var errors
            = cSharpCompilation
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToList();

        Assert.True(
            errors.Count == 0,
            "rewritten code must compile; errors: "
                + string.Join(
                    "; ",
                    errors
                        .Select(
                            diagnostic => diagnostic.ToString())));
    }
}
