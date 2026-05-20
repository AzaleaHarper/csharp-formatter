using System.Linq;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerDefenseInDepthTests
{
    [Fact]
    public void BuildPlan_Skips_An_Override_When_OverriddenMethod_Is_Null_Despite_Resolved_Base()
    {
        // The `override` modifier is syntactically valid but does not bind to any
        // base method — OverriddenMethod is null. `BaseType` is `object` which is
        // fully resolved, so the existing inheritance-resolved gate does not catch
        // this case. The new IsOverride-OverriddenMethod-null gate must.
        var syntaxTree = CSharpSyntaxTree.ParseText(
            """
            namespace N;
            public class C
            {
                public override void M(int b, int a) { }
            }
            """);

        var cSharpCompilation = FileSetCompilation.Create(
            [
                syntaxTree]);

        var reorderPlan
            = new ReorderPlanner(
                cSharpCompilation)
                .BuildPlan();

        Assert.Empty(
            reorderPlan
                .Permutations);
    }
}
