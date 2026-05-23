using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class WorkspaceModelTests
{
    [Fact]
    public void ProjectCompilationsContaining_Returns_Every_Compilation_Whose_Tree_Has_The_File()
    {
        var sharedTreeNet8
            = CSharpSyntaxTree.ParseText(
                "class Shared { }",
                path: "/repo/Shared.cs");

        var sharedTreeNet9
            = CSharpSyntaxTree.ParseText(
                "class Shared { }",
                path: "/repo/Shared.cs");

        var net9OnlyTree
            = CSharpSyntaxTree.ParseText(
                "class New { }",
                path: "/repo/New.cs");

        var net8
            = ProjectCompilationFactory.Of(
                CSharpCompilation.Create(
                    "net8",
                    syntaxTrees: [
                        sharedTreeNet8
                    ]),
                "/repo/SharedProject.csproj",
                new TargetFramework(
                    "net8.0"));

        var net9
            = ProjectCompilationFactory.Of(
                CSharpCompilation.Create(
                    "net9",
                    syntaxTrees: [
                        sharedTreeNet9,
                        net9OnlyTree
                    ]),
                "/repo/SharedProject.csproj",
                new TargetFramework(
                    "net9.0"));

        var workspaceModel
            = new WorkspaceModel(
                [
                    net8,
                    net9
                ],
                FormattingScope: [
                    "/repo/Shared.cs"
                ],
                Universe: [
                    "/repo/New.cs",
                    "/repo/Shared.cs"
                ]);

        Assert.Equal(
            [
                "net8.0",
                "net9.0"
            ],
            workspaceModel
                .ProjectCompilationsContaining(
                    "/repo/Shared.cs")
                .Select(
                    projectCompilation =>
                        projectCompilation
                            .TargetFramework
                            .Moniker)
                .OrderBy(moniker => moniker));

        Assert.Equal(
            [
                "net9.0"
            ],
            workspaceModel
                .ProjectCompilationsContaining(
                    "/repo/New.cs")
                .Select(
                    projectCompilation =>
                        projectCompilation
                            .TargetFramework
                            .Moniker));
    }
}
