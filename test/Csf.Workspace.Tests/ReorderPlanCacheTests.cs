using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A whole-set plan built with a <see cref="WorkspaceAnalysisCache"/> is the plan a build
/// without one produces, over the same model: cold, after a refresh that rebuilds one
/// compilation's reverse cone (only the cone is planned again), after a refresh whose new
/// reference blocks a family a REUSED compilation owns, and after a refresh that changes the
/// workspace-wide candidate names (everything is planned again).
/// </summary>
public sealed class ReorderPlanCacheTests
{
    private const string CallerPath
        = "/repo/App/Caller.cs";

    private const string CallerSource
        = "public class Caller { void Use() { Util.M(1, 2); } }";

    private const string OtherKey
        = "M:Other.N(System.Int32,System.Int32)";

    private const string OtherPath
        = "/repo/Other/Other.cs";

    private const string OtherSource
        = "public class Other { public void N(int zed, int alpha) { } void Use() { N(1, 2); } }";

    private const string UtilKey
        = "M:Util.M(System.Int32,System.Int32)";

    private const string UtilPath
        = "/repo/Lib/Util.cs";

    private const string UtilSource
        = "public static class Util { public static void M(int zed, int alpha) { } }";

    [Fact]
    public void A_Cold_Build_With_A_Cache_Plans_Everything_And_Matches_A_Build_Without_One()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        WorkspaceAnalysisCache analysisCache
            = new();

        var cachedPlan
            = Build(
                analysisCache,
                workspaceModel);

        AssertSamePlan(
            Build(
                null,
                workspaceModel),
            cachedPlan);

        Assert
            .Equal(
                [
                    OtherKey,
                    UtilKey
                ],
                cachedPlan
                    .FamilyKeys
                    .Order(
                        StringComparer.Ordinal)
                    .ToArray());

        Assert
            .Equal(
                3,
                analysisCache
                    .LastPlannedCompilationCount);

        Assert
            .Equal(
                0,
                analysisCache
                    .LastReusedCompilationCount);
    }

    [Fact]
    public void A_Compilation_Whose_Own_Gate_Blocked_Its_Candidate_Is_Still_Reused()
    {
        // Other's N is a candidate its own gate blocks (a method group). The gate drops it
        // from the planner's live set; the kept planner must still contribute the names it
        // COLLECTED, or the fingerprint of every later run differs and nothing is ever reused.
        var workspaceModel
            = ThreeProjectWorkspace(
                "public class Other { public void N(int zed, int alpha) { } System.Action<int, int> Use() => N; }");

        WorkspaceAnalysisCache analysisCache
            = new();

        var first
            = Build(
                analysisCache,
                workspaceModel);

        Assert
            .Equal(
                [
                    UtilKey
                ],
                first
                    .FamilyKeys
                    .ToArray());

        var refreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CallerPath] = "public class Caller { void Use() { Util.M(1, 2); Util.M(3, 4); } }",
                    });

        var cachedPlan
            = Build(
                analysisCache,
                refreshed);

        AssertSamePlan(
            Build(
                null,
                refreshed),
            cachedPlan);

        Assert
            .Equal(
                1,
                analysisCache
                    .LastPlannedCompilationCount);

        Assert
            .Equal(
                2,
                analysisCache
                    .LastReusedCompilationCount);
    }

    [Fact]
    public void A_Refresh_Plans_Only_The_Rebuilt_Cone_And_Matches_A_Fresh_Build()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        WorkspaceAnalysisCache analysisCache
            = new();

        Build(
            analysisCache,
            workspaceModel);

        // The caller gains a second call: its compilation is rebuilt, the two others keep
        // their instance.
        var refreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CallerPath] = "public class Caller { void Use() { Util.M(1, 2); Util.M(3, 4); } }",
                    });

        var cachedPlan
            = Build(
                analysisCache,
                refreshed);

        AssertSamePlan(
            Build(
                null,
                refreshed),
            cachedPlan);

        Assert
            .Equal(
                2,
                cachedPlan
                    .Count);

        Assert
            .Equal(
                1,
                analysisCache
                    .LastPlannedCompilationCount);

        Assert
            .Equal(
                2,
                analysisCache
                    .LastReusedCompilationCount);
    }

    [Fact]
    public void A_Refresh_That_Changes_The_Candidate_Names_Plans_Everything_Again()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        WorkspaceAnalysisCache analysisCache
            = new();

        Build(
            analysisCache,
            workspaceModel);

        // A new candidate in the caller: the gate's workspace-wide name filter is another
        // one, so the kept plans of the unchanged compilations cannot stand for it.
        var refreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CallerPath] = "public class Caller { void Use() { Util.M(1, 2); P(3, 4); } void P(int zed, int alpha) { } }",
                    });

        var cachedPlan
            = Build(
                analysisCache,
                refreshed);

        AssertSamePlan(
            Build(
                null,
                refreshed),
            cachedPlan);

        Assert
            .Equal(
                3,
                cachedPlan
                    .Count);

        Assert
            .Equal(
                3,
                analysisCache
                    .LastPlannedCompilationCount);

        Assert
            .Equal(
                0,
                analysisCache
                    .LastReusedCompilationCount);
    }

    [Fact]
    public void A_Refreshed_Caller_Blocks_A_Family_A_Reused_Compilation_Owns()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        WorkspaceAnalysisCache analysisCache
            = new();

        Build(
            analysisCache,
            workspaceModel);

        // The caller now names Util.M in a shape csf cannot rewrite. Util's compilation is
        // unchanged and its plan reused; the intersection must still drop the family on the
        // caller's new cross-compilation block.
        var refreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CallerPath] = "public class Caller { string Use() => nameof(Util.M); }",
                    });

        var cachedPlan
            = Build(
                analysisCache,
                refreshed);

        AssertSamePlan(
            Build(
                null,
                refreshed),
            cachedPlan);

        Assert
            .Equal(
                [
                    OtherKey
                ],
                cachedPlan
                    .FamilyKeys
                    .ToArray());

        Assert
            .Equal(
                2,
                analysisCache
                    .LastReusedCompilationCount);
    }

    [Fact]
    public void A_Second_Build_Over_The_Same_Model_Reuses_Every_Compilation()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        WorkspaceAnalysisCache analysisCache
            = new();

        var first
            = Build(
                analysisCache,
                workspaceModel);

        var second
            = Build(
                analysisCache,
                workspaceModel);

        AssertSamePlan(
            first,
            second);

        Assert
            .Equal(
                0,
                analysisCache
                    .LastPlannedCompilationCount);

        Assert
            .Equal(
                3,
                analysisCache
                    .LastReusedCompilationCount);
    }

    private static WholeSetReorderPlan Build(
        WorkspaceAnalysisCache? analysisCache,
        WorkspaceModel workspaceModel)
        => WholeSetReorderPlanBuilder
            .Build(
                workspaceModel
                    .Compilations,
                workspaceModel
                    .Outcomes,
                planCache: analysisCache
                    ?.Plans);

    private static void AssertSamePlan(
        WholeSetReorderPlan expected,
        WholeSetReorderPlan actual)
    {
        Assert
            .Equal(
                expected
                    .FamilyKeys
                    .Order(
                        StringComparer.Ordinal),
                actual
                    .FamilyKeys
                    .Order(
                        StringComparer.Ordinal));

        foreach (var familyKey in expected
            .FamilyKeys)
        {
            Assert
                .Equal(
                    expected
                        .PermutationForFamilyKey(
                            familyKey),
                    actual
                        .PermutationForFamilyKey(
                            familyKey));
        }
    }

    [Fact]
    public void Fingerprints_Differ_Exactly_When_The_Names_Differ()
    {
        var workspaceModel
            = ThreeProjectWorkspace();

        var utilNames
            = NamesOf(
                workspaceModel
                    .Compilations[1]);

        var otherNames
            = NamesOf(
                workspaceModel
                    .Compilations[2]);

        Assert
            .Equal(
                utilNames
                    .Fingerprint(),
                NamesOf(
                    workspaceModel
                        .Compilations[1])
                    .Fingerprint());

        Assert
            .NotEqual(
                utilNames
                    .Fingerprint(),
                otherNames
                    .Fingerprint());
    }

    // App (the caller) references Lib (Util); Other stands alone with a candidate of its own.
    private static WorkspaceModel ThreeProjectWorkspace(
        string otherSource = OtherSource)
    {
        var utilCompilation
            = CompilationOf(
                "Lib",
                UtilPath,
                UtilSource);

        var callerCompilation
            = CompilationOf(
                "App",
                CallerPath,
                CallerSource,
                utilCompilation);

        var otherCompilation
            = CompilationOf(
                "Other",
                OtherPath,
                otherSource);

        return new WorkspaceModel(
            Compilations: [
                ProjectCompilationFactory
                    .Of(
                        callerCompilation,
                        "/repo/App/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ProjectCompilationFactory
                    .Of(
                        utilCompilation,
                        "/repo/Lib/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
                ProjectCompilationFactory
                    .Of(
                        otherCompilation,
                        "/repo/Other/Other.csproj",
                        new TargetFramework(
                            "net9.0")),
            ],
            FormattingScope: [],
            Universe: [
                CallerPath,
                UtilPath,
                OtherPath
            ]);
    }

    private static CSharpCompilation CompilationOf(
        string assemblyName,
        string path,
        string source,
        params CSharpCompilation[] referenced)
        => CSharpCompilation
            .Create(
                assemblyName,
                [
                    CSharpSyntaxTree
                        .ParseText(
                            source,
                            path: path)
                ],
                FileSetCompilation
                    .Create(
                        [])
                    .References
                    .Concat(
                        referenced
                            .Select(
                                compilation => compilation
                                    .ToMetadataReference())),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

    private static ReorderCandidateNames NamesOf(
        ProjectCompilation projectCompilation)
    {
        ReorderPlanner planner
            = new(
                projectCompilation
                    .Compilation);

        planner
            .CollectCandidates();

        ReorderCandidateNames names
            = new();

        planner
            .ContributeCandidateNamesTo(
                names);

        return names;
    }
}
