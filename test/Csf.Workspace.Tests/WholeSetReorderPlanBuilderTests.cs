using System.Linq;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class WholeSetReorderPlanBuilderTests
{
    [Fact]
    public void Build_Drops_A_Family_Blocked_In_Any_Tfm()
    {
        // `M` is reorderable and safe under net8.0 but used via `nameof` under
        // net9.0. The intersection drops it from BOTH compilations.
        var net8 = TfmCompilationOf(
            "net8.0",
            "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var net9 = TfmCompilationOf(
            "net9.0",
            "class C { void M(int b, int a) { } string Use() => nameof(M); }");

        var plan = WholeSetReorderPlanBuilder.Build(
            [
                net8,
                net9]);

        Assert.True(
            plan
                .IsEmpty);

        Assert.Empty(
            plan
                .ForTfm(
                    new TargetFramework(
                    "net8.0")));

        Assert.Empty(
            plan
                .ForTfm(
                    new TargetFramework(
                    "net9.0")));
    }

    private static TfmCompilation TfmCompilationOf(
        string moniker,
        string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(
            source,
            path: $"/repo/{moniker}.cs");

        return new TfmCompilation(
            FileSetCompilation.Create(
                [
                    syntaxTree]),
            new TargetFramework(
                moniker));
    }

    [Fact]
    public void Build_Keeps_A_Family_Safe_In_The_Only_Tfm()
    {
        var tfmCompilation = TfmCompilationOf(
            "net9.0",
            "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var plan = WholeSetReorderPlanBuilder.Build(
            [
                tfmCompilation]);

        Assert.False(
            plan
                .IsEmpty);

        Assert.Single(
            plan
                .ForTfm(
                    new TargetFramework(
                    "net9.0")));
    }
}
