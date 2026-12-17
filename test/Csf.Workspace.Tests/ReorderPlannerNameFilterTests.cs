using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// The safety gate skips binding any reference whose syntactic name matches no candidate
/// (the <see cref="ReorderCandidateNames"/> pre-filter). These tests prove the filter does
/// NOT open a hole: a reference that genuinely names a candidate in each of the shapes the
/// filter gates — an explicit <c>new T(...)</c>, a target-typed <c>new(...)</c>, and a
/// collection-initializer <c>Add</c> — is still inspected, so an unrewritable one still
/// blocks. Each candidate is CONSIDERED (collected in phase 1) but absent from the plan
/// (blocked by the gate), the precise "collected then blocked" property.
/// </summary>
public sealed class ReorderPlannerNameFilterTests
{
    [Fact]
    public void Gate_Still_Blocks_A_Constructor_Reached_By_An_Unrewritable_Explicit_New()
    {
        // `C(int b, int a)` is a reorder candidate; the wrong-arity `new C(1, 2, 3)` does
        // not resolve to a constructor, so it is unrewritable and must block the family.
        // The object-creation case is gated on the constructed TYPE name (`C`), so the
        // filter must still inspect it.
        var reorderPlan
            = PlanFor(
                "class C { public C(int b, int a) { } void Use() { var c = new C(1, 2, 3); } }");

        Assert
            .Single(
                reorderPlan
                    .ConsideredFamilyKeys);

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void Gate_Still_Blocks_A_Constructor_Reached_By_An_Unrewritable_Target_Typed_New()
    {
        // A target-typed `new(...)` names no type syntactically, so the filter can never
        // rule it out — it is always inspected. The wrong-arity call is unrewritable and
        // must block the candidate constructor.
        var reorderPlan
            = PlanFor(
                """class C { public C(int b, int a) { } C Use() { C c = new(1, 2, 3); return c; } }""");

        Assert
            .Single(
                reorderPlan
                    .ConsideredFamilyKeys);

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void Gate_Still_Blocks_An_Add_Reached_By_A_Collection_Initializer()
    {
        // A collection initializer calls `Add` IMPLICITLY — no `Add` token appears — so a
        // token filter would miss it. The filter instead inspects every collection
        // initializer whenever an `Add` candidate exists. `Add(int b, int a)` is a
        // candidate and the initializer element calls it positionally (unrewritable), so
        // the family must be blocked.
        var reorderPlan
            = PlanFor(
                """
                class C : System.Collections.IEnumerable
                {
                    public void Add(int b, int a) { }
                    public System.Collections.IEnumerator GetEnumerator() => throw new System.NotImplementedException();
                }

                class Use
                {
                    C Make() => new C { { 1, 2 } };
                }
                """);

        Assert
            .Single(
                reorderPlan
                    .ConsideredFamilyKeys);

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    private static ReorderPlan PlanFor(
        string source)
        => new ReorderPlanner(
            FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source)
                    ]))
            .BuildPlan();
}
