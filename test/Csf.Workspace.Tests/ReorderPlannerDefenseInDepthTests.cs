using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerDefenseInDepthTests
{
    [Fact]
    public void BuildPlan_Drops_A_Family_When_Any_In_Source_Member_Was_Filtered_Out()
    {
        // The interface decl carries [Xunit.Theory]; ConsiderMethodLike filters it
        // as a positional-data attribute. The class impl does not carry it. Same
        // signature => same family root. Without the completeness pass, the impl
        // is reordered alone and the interface decl is left at (b, a). With the
        // pass, the whole family is dropped — plan is empty.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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
            = FileSetCompilation
                .Create(
                    [
                        syntaxTree
                    ]);

        var reorderPlan
            = new ReorderPlanner(
                cSharpCompilation)
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Skips_An_Override_When_OverriddenMethod_Is_Null_Despite_Resolved_Base()
    {
        // The `override` modifier is syntactically valid but does not bind to any
        // base method — OverriddenMethod is null. `BaseType` is `object` which is
        // fully resolved, so the existing inheritance-resolved gate does not catch
        // this case. The new IsOverride-OverriddenMethod-null gate must.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
            namespace N;
            public class C
            {
                public override void M(int b, int a) { }
            }
            """);

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        syntaxTree
                    ]);

        var reorderPlan
            = new ReorderPlanner(
                cSharpCompilation)
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }
}
