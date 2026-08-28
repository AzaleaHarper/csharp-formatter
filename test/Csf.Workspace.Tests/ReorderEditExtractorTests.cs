using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderEditExtractorTests
{
    [Fact]
    public void Extract_Returns_No_Entry_For_An_Unchanged_File()
    {
        const string path
            = "/repo/Plain.cs";

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    "class Plain { void M(int a, int b) { } }",
                    path: path);

        var projectCompilation
            = ProjectCompilationFactory
                .Of(
                    FileSetCompilation
                        .Create(
                            [
                                syntaxTree
                            ]),
                    "/repo/Plain.csproj",
                    new TargetFramework(
                        "net9.0"));

        WorkspaceModel workspaceModel
            = new(
                [
                    projectCompilation
                ],
                [
                    path
                ],
                [
                    path
                ]);

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder
                .Build(
                    [
                        projectCompilation
                    ],
                    []);

        Assert
            .Empty(
                ReorderEditExtractor
                    .Extract(
                        wholeSetReorderPlan,
                        workspaceModel));
    }

    [Fact]
    public void Extract_Rewrites_The_Declaration_And_A_Caller_In_A_Separate_File()
    {
        const string callerPath
            = "/repo/App.cs";

        const string declarationPath
            = "/repo/Lib.cs";

        var declarationTree
            = CSharpSyntaxTree
                .ParseText(
                    "public class Lib { public static void M(int b, int a) { } }",
                    path: declarationPath);

        var callerTree
            = CSharpSyntaxTree
                .ParseText(
                    "class App { void Use() { Lib.M(1, 2); } }",
                    path: callerPath);

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        declarationTree,
                        callerTree
                    ]);

        var projectCompilation
            = ProjectCompilationFactory
                .Of(
                    cSharpCompilation,
                    "/repo/Lib.csproj",
                    new TargetFramework(
                        "net9.0"));

        WorkspaceModel workspaceModel
            = new(
                [
                    projectCompilation
                ],
                FormattingScope: [
                    callerPath
                ],
                Universe: [
                    callerPath,
                    declarationPath
                ]);

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder
                .Build(
                    [
                        projectCompilation
                    ],
                    []);

        var rewrites
            = ReorderEditExtractor
                .Extract(
                    wholeSetReorderPlan,
                    workspaceModel);

        // The declaration's parameters are sorted (a before b); the caller's
        // arguments are permuted to match.
        Assert
            .Contains(
                "M(int a, int b)",
                rewrites[declarationPath]);

        Assert
            .Contains(
                "Lib.M(2, 1)",
                rewrites[callerPath]);
    }
}
