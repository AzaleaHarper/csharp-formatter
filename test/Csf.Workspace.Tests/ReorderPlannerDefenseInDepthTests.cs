using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerDefenseInDepthTests
{
    [Fact]
    public void BuildPlan_Drops_A_Family_When_Any_In_Source_Member_Was_Filtered_Out()
    {
        // The interface declaration carries [Xunit.Theory], a positional-data attribute that
        // excludes it; the class implementation does not, yet shares its family root. Reordering
        // the implementation alone would leave the interface at (b, a), so the whole family must be
        // dropped.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
            namespace N;

            public interface IConsumer
            {
                [Xunit.Theory]
                void Consume(int b, int a);
            }

            public class Consumer : IConsumer
            {
                public void Consume(int b, int a) { }
            }

            namespace Xunit
            {
                public class TheoryAttribute : System.Attribute { }
            }
            """);

        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    syntaxTree,
                ]);

        var reorderPlan
            = new ReorderPlanner(
                cSharpCompilation)
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);
    }

    [Fact]
    public void BuildPlan_Skips_An_Override_When_OverriddenMethod_Is_Null_Despite_Resolved_Base()
    {
        // The `override` modifier is valid syntax but binds no base method (OverriddenMethod is
        // null), while the base type `object` is fully resolved, so only an
        // IsOverride-with-null-OverriddenMethod check catches it.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
            namespace N;
            public class C
            {
                public override void M(int b, int a) { }
            }
            """);

        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    syntaxTree,
                ]);

        var reorderPlan
            = new ReorderPlanner(
                cSharpCompilation)
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);
    }
}
