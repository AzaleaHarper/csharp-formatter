using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>useWorkspace: true</c> and <c>useWorkspace: false</c> must produce byte-identical output
/// for files whose semantic-rewriter decisions resolve against the BCL-only fallback
/// compilation: the rewriters' own safety floors make that fallback sound, so
/// <c>--no-workspace</c> must not skip the semantic phase.
/// <see cref="Rewriter_Parity_For_Unused_Usings_With_No_Csproj"/> covers the rewrite phase's
/// <c>semanticModelNeeded</c> predicate through the unused-using rule;
/// <see cref="ChainChop_Parity_For_Lowercase_Type_Alias"/> covers the render phase's
/// <c>RenderModelFor</c> through chain-chop's receiver classification.
/// </summary>
public class FormatRunnerNoWorkspaceBclFallbackTests
    : IDisposable
{
    private readonly string _tempDir;

    public FormatRunnerNoWorkspaceBclFallbackTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-no-workspace-bcl-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempDir);
    }

    [Fact]
    public async Task ChainChop_Parity_For_Lowercase_Type_Alias()
    {
        // A using alias with a LOWERCASE name for a BCL type (System.String): chain-chop's casing
        // heuristic takes the lowercase receiver for a value and would chop, while a semantic model
        // knows `s` is a type and keeps it inline. Both modes must resolve it through the BCL fallback.
        //
        // The padded signature and long literal arguments push the chain over csf's wrap budget, so
        // the classification shows in the output; if a change to the budget stops that, lengthen the
        // padding until the chain crosses it again.
        var fixturePath
            = await WriteFixtureAsync(
                "chainchop.cs",
                "using s = System.String;\n\nnamespace Foo;\n\npublic class Bar\n{\n    public string LongMethodNameThatPushesThingsOut(int padArg1, int padArg2, int padArg3)\n        => s.Concat(\"aaaaaaaaaaaaaaaaaaaaaaaaaa\", \"bbbbbbbbbbbbbbbbbbbbbbbbbb\");\n}\n");

        var (
            workspaceText,
            noWorkspaceText)
            = await FormatBothModesAsync(
                fixturePath);

        Assert.Equal(
            workspaceText,
            noWorkspaceText);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

        if (Directory.Exists(
            _tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }
    }

    [Fact]
    public async Task Rewriter_Parity_For_Unused_Usings_With_No_Csproj()
    {
        // Unused usings whose namespaces bind against the BCL fallback: UnusedUsingRewriter removes
        // both, in either mode.
        var fixturePath
            = await WriteFixtureAsync(
                "rewriter.cs",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n");

        var (
            workspaceText,
            noWorkspaceText)
            = await FormatBothModesAsync(
                fixturePath);

        Assert.Equal(
            workspaceText,
            noWorkspaceText);
    }

    private async Task<string> WriteFixtureAsync(
        string name,
        string source)
    {
        var path
            = Path.Combine(
                _tempDir,
                name);

        await File.WriteAllTextAsync(
            path,
            source);

        return path;
    }

    private static async Task<(string Workspace, string NoWorkspace)> FormatBothModesAsync(
        string fixturePath)
    {
        FormatRunner formatRunner
            = new();

        var workspaceResult
            = await formatRunner
                .FormatAsync(
                    captureText: true,
                    checkOnly: true,
                    path: fixturePath,
                    useWorkspace: true);

        Assert.NotEqual(
            FormatStatus.Errored,
            workspaceResult.Status);

        var noWorkspaceResult
            = await formatRunner
                .FormatAsync(
                    captureText: true,
                    checkOnly: true,
                    path: fixturePath,
                    useWorkspace: false);

        Assert.NotEqual(
            FormatStatus.Errored,
            noWorkspaceResult.Status);

        Assert.NotNull(
            workspaceResult.FormattedText);

        Assert.NotNull(
            noWorkspaceResult.FormattedText);

        return (
            workspaceResult.FormattedText,
            noWorkspaceResult.FormattedText);
    }
}
