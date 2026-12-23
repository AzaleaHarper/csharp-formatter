using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The chain layout (spec § 4) asks a semantic model what a receiver is, and in workspace mode
/// that model must be the project's: a rewriter that returns a new root leaves it in a tree with
/// no path, by which the workspace finds the file's compilation, and a render bound against the
/// BCL alone would read the project's own types by their casing.
/// </summary>
[Collection("ActiveWorkspace")]
public sealed class WorkspaceRenderModelTests
{
    private const string Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    // One method: a syntactic rewriter returns a new root for a block body. A private helper
    // declared after a public method that does not use it: the newspaper reorder (spec § 7)
    // after the syntactic pipeline moves it and returns a new root too.
    [Theory]
    [InlineData(
        "    public string M()\n    {\n        return factory.Create(1).ToString();\n    }\n")]
    [InlineData(
        "    public int A()\n    {\n        return Helper();\n    }\n\n    public string B()\n    {\n        return factory.Create(1).ToString();\n    }\n\n    private int Helper()\n    {\n        return 1;\n    }\n")]
    public async Task The_Render_Binds_In_The_Projects_Compilation(
        string members)
    {
        // `factory` is a type of the project's own whose name reads as a value by casing, so
        // in a chain of two links its first link stays on it only when the model that
        // classifies it is the project's (a single call lays out the same either way).
        var formatted
            = await RestoredProjectFormat.FormatAsync(
                otherSource: "namespace N;\n\npublic static class factory\n{\n    public static int Create(int n) => n;\n}\n",
                projectXml: Project,
                source: "namespace N;\n\npublic class Holder\n{\n"
                    + members
                    + "}\n",
                targets: [
                    "net11.0",
                ]);

        Assert.Contains(
            "return factory.Create(1)\n            .ToString();\n",
            formatted.ReplaceLineEndings("\n"));
    }
}
