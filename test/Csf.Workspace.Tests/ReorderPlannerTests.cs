using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderPlannerTests
{
    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_A_FakeItEasy_Arguments_Element_Access()
    {
        // #285 round 3: FakeItEasy's ArgumentCollection exposes positional reads as
        // `call.Arguments[0]` — an element access ONE HOP off the callback
        // parameter through a MEMBER ACCESS, not a bare `call[0]`.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_A_GetArgument_Positional_Accessor()
    {
        // FakeItEasy's IFakeObjectCall.GetArgument<T>(int index) is the same
        // positional-index-bound accessor shape as NSubstitute's ArgAt.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_ArgAt_Positional_Accessor()
    {
        // The #285 shape: a candidate call whose arguments read an NSubstitute-style
        // CallInfo BY POSITIONAL INDEX. The call resolves cleanly, but permuting its
        // argument expressions would re-pair each ArgAt index with the wrong slot,
        // so the family is blocked — and exported through the cross-project
        // unrewritable-reference channel, because the candidate may be owned by a
        // different compilation.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_Args_Method_Element_Access()
    {
        // #285 round 3: NSubstitute's `ci.Args()[0]` — an element access ONE HOP
        // off the callback parameter through a PARAMETERLESS INVOCATION, not a
        // member access. The other one-hop shape the required fix must cover.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Family_Called_Near_An_Element_Access_Positional_Read()
    {
        // #285 round 3: NSubstitute's CallInfo exposes positional access as an
        // INDEXER (`ci[0]`), not only the ArgAt METHOD — round 2's invocation-only
        // scan never reaches this shape, so the family survived unblocked while
        // `x[0]`/`x[1]` still bind the mocked call's slot ORDER.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Mocked_Indexer_Called_Near_A_Positional_Accessor()
    {
        // Escape 1 (#285 round 2): a MULTI-PARAMETER indexer candidate is referenced
        // by ELEMENT ACCESS (`c[a, b]`), not by an invocation, so without an
        // element-access case in the gate the mocked indexer setup was approved by
        // ABSENCE of inspection — and its arguments reordered — while the CallInfo
        // reads its slots by positional index. The family must be blocked.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Mocked_Indexer_Called_Near_An_Element_Access_Positional_Read()
    {
        // #285 round 3, revisiting round 2's escape 1: the same element-access
        // accessor shape as above, this time nearby a MULTI-PARAMETER indexer
        // candidate that is itself referenced by element access (`c[a, b]`), not
        // an invocation — both the candidate site and the accessor are element
        // accesses in this shape.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Blocks_A_Named_Method_Forwarder_Reading_A_Positional_Accessor()
    {
        // Escape 2 (#285 round 2): the forwarding callback is a NAMED METHOD, not a
        // lambda, so the CallInfo stand-in (`call`) is an ordinary method parameter.
        // The receiver check must accept a method / local-function parameter, not
        // only an anonymous-function parameter, or the candidate call inside the
        // forwarder is reordered and the positional reads misalign.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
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

        Assert
            .Contains(
                reorderPlan
                    .ConsideredFamilyKeys
                    .Single(),
                reorderPlan
                    .UnrewritableReferenceFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Keeps_A_Blocked_Family_In_ConsideredFamilyKeys_But_Not_In_Permutations()
    {
        // `nameof(M)` is a non-rewritable use — the gate blocks the family, but it
        // was still CONSIDERED, so the intersection must still see it.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class C { void M(int b, int a) { } string Use() => nameof(M); }");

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

        Assert
            .Single(
                reorderPlan
                    .ConsideredFamilyKeys);
    }

    [Fact]
    public void BuildPlan_Records_A_Survivor_With_Its_Family_Key()
    {
        // `M(int b, int a)` has a non-identity canonical order and a plain call —
        // it survives the gate.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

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

        Assert
            .Single(
                reorderPlan
                    .FamilyKeyOf);

        Assert
            .Contains(
                reorderPlan
                    .FamilyKeyOf
                    .Values
                    .Single(),
                reorderPlan
                    .ConsideredFamilyKeys);
    }
}
