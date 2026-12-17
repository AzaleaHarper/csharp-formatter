using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerTests
{
    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_A_FakeItEasy_Arguments_Element_Access()
    {
        // FakeItEasy's ArgumentCollection reads positionally as `call.Arguments[0]`: an element
        // access one hop off the callback parameter through a member access, not a bare `call[0]`.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface IArgumentCollection { object this[int index] { get; } }
                interface IFakeObjectCall { IArgumentCollection Arguments { get; } }
                class C
                {
                    int M(int b, int a) => a;
                    void Use(Func<IFakeObjectCall, int> f) { }
                    void Go() { Use(call => M((int)call.Arguments[0], (int)call.Arguments[1])); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_A_GetArgument_Positional_Accessor()
    {
        // FakeItEasy's IFakeObjectCall.GetArgument<T>(int index) is the same
        // positional-index-bound accessor shape as NSubstitute's ArgAt.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface IFakeCall { T GetArgument<T>(int index); }
                class C
                {
                    int M(int b, int a) => a;
                    void Use(Func<IFakeCall, int> f) { }
                    void Go() { Use(call => M(call.GetArgument<int>(0), call.GetArgument<int>(1))); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_ArgAt_Positional_Accessor()
    {
        // A candidate call whose arguments read an NSubstitute-style CallInfo by positional index.
        // The call resolves cleanly, but permuting its arguments would re-pair each ArgAt index
        // with the wrong slot, so the family is blocked, and exported through the cross-project
        // unrewritable-reference channel because another compilation may own the candidate.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { T ArgAt<T>(int position); }
                class C
                {
                    int M(int b, int a) => a;
                    void Use(Func<ICallInfo, int> f) { }
                    void Go() { Use(x => M(x.ArgAt<int>(0), x.ArgAt<int>(1))); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_Args_Method_Element_Access()
    {
        // NSubstitute's `ci.Args()[0]`: an element access one hop off the callback parameter
        // through a parameterless invocation, the other one-hop shape.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { object[] Args(); }
                class C
                {
                    int M(int b, int a) => a;
                    void Use(Func<ICallInfo, int> f) { }
                    void Go() { Use(x => M((int)x.Args()[0], (int)x.Args()[1])); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_Element_Access_Positional_Read()
    {
        // NSubstitute's CallInfo also reads positionally through an indexer (`ci[0]`), not only the
        // ArgAt method; an invocation-only scan would miss it while `x[0]`/`x[1]` still bind the
        // mocked call's slot order.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { object this[int index] { get; } }
                class C
                {
                    int M(int b, int a) => a;
                    void Use(Func<ICallInfo, int> f) { }
                    void Go() { Use(x => M((int)x[0], (int)x[1])); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Mocked_Indexer_Called_Near_A_Positional_Accessor()
    {
        // A multi-parameter indexer candidate is referenced by element access (`c[a, b]`), not an
        // invocation. Without an element-access case the gate would approve the mocked indexer
        // setup unseen and reorder its arguments while the CallInfo reads its slots by position.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { T ArgAt<T>(int position); }
                class C
                {
                    int this[int b, int a] => a;
                    void Use(Func<ICallInfo, int> f) { }
                    void Go(C c) { Use(x => c[x.ArgAt<int>(0), x.ArgAt<int>(1)]); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Mocked_Indexer_Called_Near_An_Element_Access_Positional_Read()
    {
        // The element-access accessor shape beside a multi-parameter indexer candidate that is
        // itself referenced by element access (`c[a, b]`): both the candidate site and the accessor
        // are element accesses.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { object this[int index] { get; } }
                class C
                {
                    int this[int b, int a] => a;
                    void Use(Func<ICallInfo, int> f) { }
                    void Go(C c) { Use(x => c[(int)x[0], (int)x[1]]); }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Named_Method_Forwarder_Reading_A_Positional_Accessor()
    {
        // The forwarding callback is a named method, not a lambda, so the CallInfo stand-in
        // (`call`) is an ordinary method parameter. The receiver check must accept a method or
        // local-function parameter too, or the candidate call inside the forwarder is reordered and
        // the positional reads misalign.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                """
                using System;
                interface ICallInfo { T ArgAt<T>(int position); }
                class C
                {
                    int M(int b, int a) => a;
                    int Forward(ICallInfo call) => M(call.ArgAt<int>(0), call.ArgAt<int>(1));
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation.Create(
                    [
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Contains(
            reorderPlan
                .ConsideredFamilyKeys
                .Single(),
            reorderPlan.UnrewritableReferenceFamilyKeys);
    }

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
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Empty(
            reorderPlan.Permutations);

        Assert.Single(
            reorderPlan.ConsideredFamilyKeys);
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
                        syntaxTree,
                    ]))
                .BuildPlan();

        Assert.Single(
            reorderPlan.Permutations);

        Assert.Single(
            reorderPlan.FamilyKeyOf);

        Assert.Contains(
            reorderPlan
                .FamilyKeyOf
                .Values
                .Single(),
            reorderPlan.ConsideredFamilyKeys);
    }
}
