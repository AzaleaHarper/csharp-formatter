using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderEligibilityTests
{
    [Fact]
    public void A_Degraded_Project_Is_Unsafe_And_Freezes_Its_Dependencies()
    {
        var outcomes
            = new[]
            {
                Outcome(
                    "Core",
                    ProjectSoundness.Sound),
                Outcome(
                    "Lib",
                    ProjectSoundness.Degraded,
                    "Core"),
            };

        var safe
            = ReorderEligibility.ReorderSafeProjectPaths(outcomes);

        Assert.Empty(safe);
    }

    [Fact]
    public void A_Failed_Consumer_Freezes_Everything_It_Depends_On()
    {
        // App(Failed) -> Lib -> Core. App's stale call sites into Lib/Core are invisible,
        // so Lib and Core are frozen. An independent Tools -> Core: Tools stays safe; Core
        // is frozen because the unsound App reaches it.
        var outcomes
            = new[]
            {
                Outcome(
                    "Core",
                    ProjectSoundness.Sound),
                Outcome(
                    "Lib",
                    ProjectSoundness.Sound,
                    "Core"),
                Outcome(
                    "App",
                    ProjectSoundness.Failed,
                    "Lib"),
                Outcome(
                    "Tools",
                    ProjectSoundness.Sound,
                    "Core"),
            };

        var safe
            = ReorderEligibility.ReorderSafeProjectPaths(outcomes);

        Assert.Equal(
            [
                "Tools",
            ],
            safe.OrderBy(p => p));
    }

    [Fact]
    public void A_Project_With_Unseen_Consumers_Spreads_To_What_It_Depends_On()
    {
        // App -> Outside -> Core, Tools -> Core. Outside's consumers csf never saw can
        // reference Core too, so both keep their signatures; App and Tools do not.
        var outcomes
            = new[]
            {
                Outcome(
                    "Core",
                    ProjectSoundness.Sound),
                Outcome(
                    "Outside",
                    ProjectSoundness.Sound,
                    "Core") with
                {
                    ConsumersSeen = false,
                },
                Outcome(
                    "App",
                    ProjectSoundness.Sound,
                    "Outside"),
                Outcome(
                    "Tools",
                    ProjectSoundness.Sound,
                    "Core"),
            };

        Assert.Equal(
            [
                "Core",
                "Outside",
            ],
            ReorderEligibility.ProjectPathsWithUnseenCallers(outcomes)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void All_Sound_Marks_Every_Project_Safe()
    {
        var outcomes
            = new[]
            {
                Outcome(
                    "Core",
                    ProjectSoundness.Sound),
                Outcome(
                    "Lib",
                    ProjectSoundness.Sound,
                    "Core"),
                Outcome(
                    "App",
                    ProjectSoundness.Sound,
                    "Lib"),
            };

        var safe
            = ReorderEligibility.ReorderSafeProjectPaths(outcomes);

        Assert.Equal(
            [
                "App",
                "Core",
                "Lib",
            ],
            safe.OrderBy(p => p));
    }

    private static ProjectLoadOutcome Outcome(
        string path,
        ProjectSoundness soundness,
        params string[] references)
        => new(
            Project(
                path,
                references),
            soundness,
            soundness == ProjectSoundness.Sound
                ? null
                : "test");

    // Builds a ProjectFile at the given path that depends on `references` (project paths), every
    // dependency non-private.
    private static ProjectFile Project(
        string path,
        params string[] references)
        => new(
            CompileFiles: [],
            ConditionalDefineConstants: [],
            DefineConstants: [],
            ImplicitUsingsEnabled: false,
            InternalsVisibleToAssemblies: [],
            LangVersions: new Dictionary<TargetFramework, string>(),
            NullableContextOptions: NullableContextOptions.Disable,
            ProjectFilePath: path,
            ProjectReferences: references
                .Select(
                    reference => new ProjectReferenceEntry(
                        Path: reference,
                        PrivateAssetsAll: false))
                .ToList(),
            TargetFrameworks: []);

    [Fact]
    public void Prune_Drops_A_Family_Whose_Declaring_Project_Is_Unknown()
    {
        // Positive-proof: a family with no entry in the declaring-project map cannot be proven
        // safe, so it is dropped even when the safe set is non-empty.
        WholeSetReorderPlan plan
            = new(
                new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["M:Unknown.X.H(System.Int32,System.String)"]
                        =
                        [
                            1,
                            0,
                        ],
                });

        var pruned
            = ReorderEligibility.PruneToSafeProjects(
                new Dictionary<string, string>(StringComparer.Ordinal),
                plan,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    "Core",
                    "Lib",
                });

        Assert.Null(
            pruned.PermutationForFamilyKey(
                "M:Unknown.X.H(System.Int32,System.String)"));
    }

    [Fact]
    public void Prune_Drops_Families_Whose_Declaring_Project_Is_Unsafe()
    {
        WholeSetReorderPlan plan
            = new(
                new Dictionary<string, int[]>(StringComparer.Ordinal)
                {
                    ["M:Core.B.G(System.Int32,System.String)"]
                        =
                        [
                            1,
                            0,
                        ],
                    ["M:Lib.A.F(System.Int32,System.String)"]
                        =
                        [
                            1,
                            0,
                        ],
                });

        Dictionary<string, string> declaringProjectPathByFamilyKey
            = new(StringComparer.Ordinal)
            {
                ["M:Core.B.G(System.Int32,System.String)"] = "Core",
                ["M:Lib.A.F(System.Int32,System.String)"] = "Lib",
            };

        var pruned
            = ReorderEligibility.PruneToSafeProjects(
                declaringProjectPathByFamilyKey,
                plan,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    "Core",
                });

        Assert.Null(
            pruned.PermutationForFamilyKey(
                "M:Lib.A.F(System.Int32,System.String)"));

        var permutation
            = pruned.PermutationForFamilyKey(
                "M:Core.B.G(System.Int32,System.String)");

        Assert.NotNull(permutation);

        Assert.Equal(
            [
                1,
                0,
            ],
            permutation);
    }
}
