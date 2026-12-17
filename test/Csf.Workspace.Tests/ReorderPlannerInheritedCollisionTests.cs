using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

// #276: the overload-collision gate checked DECLARED members only. A reorder
// that gives a derived method the exact signature of an INHERITED one compiles
// with at most a CS0108 warning — and every call site that bound the base
// method silently rebinds to the derived one.
public sealed class ReorderPlannerInheritedCollisionTests
{
    [Fact]
    public void BuildPlan_Blocks_A_Reorder_Colliding_Across_An_Intermediate_Base()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                public class B { public void M(int x, string y) { } }
                public class Mid : B { }
                public class D : Mid { public void M(string z, int a) { } }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Reorder_Colliding_With_An_Inherited_Interface_Signature()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                public interface IBase { void M(int x, string y); }
                public interface IDerived : IBase { void M(string z, int a); }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Reorder_Colliding_With_An_Inherited_Signature()
    {
        // The issue's shape: D.M's alphabetical reorder produces (int a, string z)
        // — exactly B.M's signature. d.M(1, "s") calls that bound B.M would
        // silently start calling D.M.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                public class B { public void M(int x, string y) { } }
                public class D : B { public void M(string z, int a) { } }
                public class Use { void F(D d) => d.M("s", 1); }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Still_Reorders_When_The_Inherited_Same_Name_Method_Differs_In_Arity()
    {
        // Control: an inherited M with a DIFFERENT arity cannot be collided
        // into — the derived reorder must stay eligible.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                public class B { public void M(int x) { } }
                public class D : B { public void M(string z, int a) { } }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Single(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Still_Reorders_When_The_Matching_Signature_Is_On_An_Unrelated_Type()
    {
        // Control: the walk covers the INHERITANCE chain only — a same-shape
        // method on an unrelated type is no collision.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                public class Other { public void M(int a, string z) { } }
                public class D { public void M(string z, int a) { } }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Single(
                reorderPlan
                    .Permutations);
    }
}
