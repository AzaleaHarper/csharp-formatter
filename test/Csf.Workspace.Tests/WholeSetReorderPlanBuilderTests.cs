using Csf.Workspace;
using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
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
        var net8
            = ProjectCompilationOf(
                "net8.0",
                "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var net9
            = ProjectCompilationOf(
                "net9.0",
                "class C { void M(int b, int a) { } string Use() => nameof(M); }");

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    net8,
                    net9
                ]);

        Assert.True(
            wholeSetReorderPlan
                .IsEmpty);
    }

    private static ProjectCompilation ProjectCompilationOf(
        string moniker,
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source,
                path: $"/repo/{moniker}.cs");

        return ProjectCompilationFactory.Of(
            FileSetCompilation.Create(
                [
                    syntaxTree
                ]),
            $"/repo/Test.{moniker}.csproj",
            new TargetFramework(
                moniker));
    }

    [Fact]
    public void Build_Keeps_A_Family_Safe_In_The_Only_Tfm()
    {
        var projectCompilation
            = ProjectCompilationOf(
                "net9.0",
                "class C { void M(int b, int a) { } void Use() { M(1, 2); } }");

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder.Build(
                [
                    projectCompilation
                ]);

        Assert.False(
            wholeSetReorderPlan
                .IsEmpty);

        Assert.Equal(
            1,
            wholeSetReorderPlan
                .Count);
    }
}
