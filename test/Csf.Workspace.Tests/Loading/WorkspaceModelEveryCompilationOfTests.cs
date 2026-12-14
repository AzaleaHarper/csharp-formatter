using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// <see cref="WorkspaceModel.EveryCompilationOf"/> gives a file's compilations only when
/// every framework of every project that compiles it has one, so a fact proven from them
/// holds wherever the file is built.
/// </summary>
public sealed class WorkspaceModelEveryCompilationOfTests
{
    private const string HolderPath
        = "/repo/P/Holder.cs";

    [Fact]
    public void Gives_A_Compilation_For_Each_Framework_The_Project_Targets()
    {
        var project
            = Project(
                "net9.0",
                "netstandard2.0");

        Assert
            .Equal(
                2,
                Model(
                    project,
                    "net9.0",
                    "netstandard2.0")
                    .EveryCompilationOf(
                        HolderPath)
                    ?.Count);
    }

    [Fact]
    public void Gives_None_For_A_File_No_Project_Compiles()
        => Assert
            .Null(
                Model(
                    Project(
                        "net9.0"),
                    "net9.0")
                    .EveryCompilationOf(
                        "/repo/P/Loose.cs"));

    // csf could not build the netstandard2.0 compilation (its references did not resolve),
    // so nothing proven from net9.0 alone holds for the file.
    [Fact]
    public void Gives_None_When_A_Framework_The_Project_Targets_Has_No_Compilation()
        => Assert
            .Null(
                Model(
                    Project(
                        "net9.0",
                        "netstandard2.0"),
                    "net9.0")
                    .EveryCompilationOf(
                        HolderPath));

    private static WorkspaceModel Model(
        ProjectFile project,
        params string[] compiledFrameworks)
        => new(
            Compilations: compiledFrameworks
                .Select(
                    framework =>
                        new ProjectCompilation(
                            CSharpCompilation
                                .Create(
                                    "P",
                                    [
                                        CSharpSyntaxTree
                                            .ParseText(
                                                "class Holder { }",
                                                path: HolderPath)
                                    ]),
                            project,
                            new TargetFramework(
                                framework)))
                .ToList(),
            FormattingScope: [],
            Universe: [],
            DeclaredProjects: [
                project
            ]);

    private static ProjectFile Project(
        params string[] frameworks)
        => new(
            CompileFiles: [
                HolderPath
            ],
            ConditionalDefineConstants: [],
            DefineConstants: [],
            ImplicitUsingsEnabled: false,
            InternalsVisibleToAssemblies: [],
            LangVersions: new Dictionary<TargetFramework, string>(),
            NullableContextOptions: NullableContextOptions.Disable,
            ProjectFilePath: "/repo/P/P.csproj",
            ProjectReferences: [],
            TargetFrameworks: frameworks
                .Select(framework => new TargetFramework(framework))
                .ToList());
}
