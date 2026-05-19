using System.Linq;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class ReorderEditExtractorTests
{
    [Fact]
    public void Extract_Returns_No_Entry_For_An_Unchanged_File()
    {
        const string path = "/repo/Plain.cs";

        var syntaxTree = CSharpSyntaxTree.ParseText(
            "class Plain { void M(int a, int b) { } }",
            path: path);

        var tfmCompilation = new TfmCompilation(
            FileSetCompilation.Create(
                [
                    syntaxTree]),
            new TargetFramework(
                "net9.0"));

        var workspaceModel = new WorkspaceModel(
            [
                tfmCompilation],
            [
                path],
            [
                path]);

        var plan = WholeSetReorderPlanBuilder.Build(
            [
                tfmCompilation]);

        Assert.Empty(
            ReorderEditExtractor.Extract(
                workspaceModel,
                plan));
    }

    [Fact]
    public void Extract_Rewrites_The_Declaration_And_A_Caller_In_A_Separate_File()
    {
        const string declarationPath = "/repo/Lib.cs";

        const string callerPath = "/repo/App.cs";

        var declarationTree = CSharpSyntaxTree.ParseText(
            "public class Lib { public static void M(int b, int a) { } }",
            path: declarationPath);

        var callerTree = CSharpSyntaxTree.ParseText(
            "class App { void Use() { Lib.M(1, 2); } }",
            path: callerPath);

        var cSharpCompilation = FileSetCompilation.Create(
            [
                declarationTree,
                callerTree]);

        var tfmCompilation = new TfmCompilation(
            cSharpCompilation,
            new TargetFramework(
                "net9.0"));

        var workspaceModel = new WorkspaceModel(
            [
                tfmCompilation],
            FormattingScope: [
                callerPath],
            Universe: [
                callerPath,
                declarationPath]);

        var plan = WholeSetReorderPlanBuilder.Build(
            [
                tfmCompilation]);

        var rewrites = ReorderEditExtractor.Extract(
            workspaceModel,
            plan);

        // The declaration's parameters are sorted (a before b); the caller's
        // arguments are permuted to match.
        Assert.Contains(
            "M(int a, int b)",
            rewrites[declarationPath]);

        Assert.Contains(
            "Lib.M(2, 1)",
            rewrites[callerPath]);
    }
}
