using System.Linq;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerTests
{
    [Fact]
    public void BuildPlan_Keeps_A_Blocked_Family_In_ConsideredFamilyKeys_But_Not_In_Permutations()
    {
        // `nameof(M)` is a non-rewritable use — the gate blocks the family, but it
        // was still CONSIDERED, so the intersection must still see it.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { void M(int b, int a) { } string Use() => nameof(M); }");

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan
                .Permutations);

        Assert.Single(
            reorderPlan
                .ConsideredFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Records_A_Survivor_With_Its_Family_Key()
    {
        // `M(int b, int a)` has a non-identity canonical order and a plain call —
        // it survives the gate.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree
                    ]))
                .BuildPlan();

        Assert.Single(
            reorderPlan
                .Permutations);

        Assert.Single(
            reorderPlan
                .FamilyKeyOf);

        Assert.Contains(
            reorderPlan
                .FamilyKeyOf
                .Values
                .Single(),
            reorderPlan
                .ConsideredFamilyKeys);
    }
}
