using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="InitializerProofs.For"/> proves a file's initializers from the project's own
/// compilations, and proves nothing when those compilations do not hold the text being
/// reordered.
/// </summary>
public sealed class InitializerProofsTests
{
    private const string HolderPath
        = "/repo/P/Holder.cs";

    private const string HolderSource
        = "class Holder { int a = 1; int b = Compute(); int c; static int Compute() => 2; }";

    [Fact]
    public void For_Is_Null_For_A_File_No_Project_Compiles()
        => Assert
            .Null(
                new InitializerProofs(
                    Model(
                        HolderSource))
                    .For(
                        "/repo/P/Loose.cs",
                        "class Loose { }"));

    [Fact]
    public void For_Is_Null_When_A_Compilation_Holds_Another_Text()
        => Assert
            .Null(
                new InitializerProofs(
                    Model(
                        HolderSource))
                    .For(
                        HolderPath,
                        $"{HolderSource} "));

    [Fact]
    public void For_Proves_The_Text_The_Compilations_Hold()
        => Assert
            .NotNull(
                new InitializerProofs(
                    Model(
                        HolderSource))
                    .For(
                        HolderPath,
                        HolderSource));

    // The member comes from a text one comment longer, so its span names other code in the
    // compilation's tree: nothing is proven about it.
    [Fact]
    public void RunsNoCode_Is_False_For_A_Member_Parsed_From_Another_Text()
        => Assert
            .False(
                Proof()
                    .RunsNoCode(
                        Field(
                            "a",
                            $"// shifted\n{HolderSource}")));

    [Fact]
    public void RunsNoCode_Is_False_For_A_Member_Whose_Initializer_Calls()
        => Assert
            .False(
                Proof()
                    .RunsNoCode(
                        Field(
                            "b",
                            HolderSource)));

    [Fact]
    public void RunsNoCode_Is_False_For_A_Member_Without_An_Initializer()
        => Assert
            .False(
                Proof()
                    .RunsNoCode(
                        Field(
                            "c",
                            HolderSource)));

    [Fact]
    public void RunsNoCode_Is_True_For_A_Member_Whose_Initializer_Is_A_Literal()
        => Assert
            .True(
                Proof()
                    .RunsNoCode(
                        Field(
                            "a",
                            HolderSource)));

    private static FileInitializerProof Proof()
        => Assert
            .IsType<FileInitializerProof>(
                new InitializerProofs(
                    Model(
                        HolderSource))
                    .For(
                        HolderPath,
                        HolderSource));

    private static WorkspaceModel Model(
        string holderSource)
    {
        ProjectFile project
            = new(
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
                TargetFrameworks: [
                    new TargetFramework(
                        "net9.0")
                ]);

        return new WorkspaceModel(
            Compilations: [
                new ProjectCompilation(
                    FileSetCompilation
                        .Create(
                            [
                                CSharpSyntaxTree
                                    .ParseText(
                                        holderSource,
                                        path: HolderPath)
                            ]),
                    project,
                    new TargetFramework(
                        "net9.0"))
            ],
            FormattingScope: [
                HolderPath
            ],
            Universe: [
                HolderPath
            ],
            DeclaredProjects: [
                project
            ]);
    }

    private static FieldDeclarationSyntax Field(
        string name,
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source)
            .GetRoot()
            .DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(
                field =>
                    field
                        .Declaration
                        .Variables
                        .Single()
                        .Identifier
                        .ValueText
                        == name);
}
