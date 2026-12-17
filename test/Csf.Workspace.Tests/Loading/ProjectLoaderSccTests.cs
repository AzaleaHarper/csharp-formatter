using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

// Unit tests for ProjectLoader.StronglyConnectedComponents — the Tarjan SCC computation
// that drives cycle-aware build ordering. Tested directly (via InternalsVisibleTo) on
// abstract string-node graphs, isolated from the full project-load pipeline, so the
// algorithm's correctness is pinned independently of fixture/restore concerns.
public sealed class ProjectLoaderSccTests
{
    [Fact]
    public void A_Pure_Dag_Has_No_Cycle_Every_Node_Is_Its_Own_Component()
    {
        // A -> B -> C, plus an independent D -> C. No cycle anywhere, so every node is a
        // singleton component (four components, none with more than one member). This is
        // the regression guard that the SCC code never falsely groups acyclic projects.
        Dictionary<string, List<string>> outEdges
            = new(
                System
                    .StringComparer
                    .Ordinal)
            {
                ["A"] =
                [
                    "B"
                ],
                ["B"] =
                [
                    "C"
                ],
                ["C"] = [],
                ["D"] =
                [
                    "C"
                ],
            };

        var components
            = ProjectLoader
                .StronglyConnectedComponents(
                    [
                        "A",
                        "B",
                        "C",
                        "D"
                    ],
                    outEdges);

        Assert
            .Equal(
                4,
                components
                    .Count);

        Assert
            .All(
                components,
                component => Assert
                    .Single(
                        component));
    }

    [Fact]
    public void A_Three_Cycle_Collapses_Its_Members_Into_One_Component()
    {
        // A -> B -> C -> A is a single 3-cycle; D -> A is an acyclic consumer. The cycle's
        // three members form ONE component; D stays its own singleton.
        Dictionary<string, List<string>> outEdges
            = new(
                System
                    .StringComparer
                    .Ordinal)
            {
                ["A"] =
                [
                    "B"
                ],
                ["B"] =
                [
                    "C"
                ],
                ["C"] =
                [
                    "A"
                ],
                ["D"] =
                [
                    "A"
                ],
            };

        var components
            = ProjectLoader
                .StronglyConnectedComponents(
                    [
                        "A",
                        "B",
                        "C",
                        "D"
                    ],
                    outEdges);

        Assert
            .Equal(
                [
                    "A",
                    "B",
                    "C"
                ],
                ComponentContaining(
                    components,
                    "A")
                    .OrderBy(
                        node => node,
                        System
                            .StringComparer
                            .Ordinal));

        Assert
            .Single(
                ComponentContaining(
                    components,
                    "D"));
    }

    [Fact]
    public void A_Two_Cycle_Groups_Its_Members_And_Leaves_A_Standalone_Alone()
    {
        // A <-> B is a 2-cycle; C is standalone. The two cycle members share one component;
        // C is its own singleton. Mirrors the WithTwoProjectCycle integration fixture.
        Dictionary<string, List<string>> outEdges
            = new(
                System
                    .StringComparer
                    .Ordinal)
            {
                ["A"] =
                [
                    "B"
                ],
                ["B"] =
                [
                    "A"
                ],
                ["C"] = [],
            };

        var components
            = ProjectLoader
                .StronglyConnectedComponents(
                    [
                        "A",
                        "B",
                        "C"
                    ],
                    outEdges);

        Assert
            .Equal(
                [
                    "A",
                    "B"
                ],
                ComponentContaining(
                    components,
                    "A")
                    .OrderBy(
                        node => node,
                        System
                            .StringComparer
                            .Ordinal));

        Assert
            .Single(
                ComponentContaining(
                    components,
                    "C"));
    }

    // The component that contains <paramref name="node"/> (exactly one does — components
    // partition the node set).
    private static List<string> ComponentContaining(
        List<List<string>> components,
        string node)
        => components
            .Single(
                component => component
                    .Contains(
                        node));

    [Fact]
    public void Components_Are_Emitted_In_Reverse_Topological_Order()
    {
        // Tarjan emits a component only AFTER every component it depends on. For the chain
        // A -> B -> C, that means C's component precedes B's, which precedes A's — the
        // reverse-topological order CondensationLevels relies on being able to re-level.
        Dictionary<string, List<string>> outEdges
            = new(
                System
                    .StringComparer
                    .Ordinal)
            {
                ["A"] =
                [
                    "B"
                ],
                ["B"] =
                [
                    "C"
                ],
                ["C"] = [],
            };

        var components
            = ProjectLoader
                .StronglyConnectedComponents(
                    [
                        "A",
                        "B",
                        "C"
                    ],
                    outEdges);

        Assert
            .Equal(
                [
                    "C",
                    "B",
                    "A"
                ],
                components
                    .Select(
                        component => component
                            .Single()));
    }
}
