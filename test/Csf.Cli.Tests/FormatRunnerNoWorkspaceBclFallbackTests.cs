using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the invariant that <c>useWorkspace: true</c> and <c>useWorkspace: false</c>
/// produce byte-identical output for files whose semantic-rewriter decisions resolve
/// against the BCL-only fallback compilation. Tracks gitea #205 (one-shot CLI was
/// silently skipping the entire semantic phase under <c>--no-workspace</c>; the
/// rewriters' own safety floors make BCL-fallback sound — see #203 spec §1.1 for
/// the architectural argument). Two tests:
///
/// - <see cref="Rewriter_Parity_For_Unused_Usings_With_No_Csproj"/> exercises the
///   rewrite-phase <c>semanticModelNeeded</c> predicate via the unused-using rule.
/// - <see cref="ChainChop_Parity_For_Lowercase_Type_Alias"/> exercises the
///   render-phase <c>RenderModelFor</c> helper via chain-chop's receiver
///   classification.
/// </summary>
public class FormatRunnerNoWorkspaceBclFallbackTests
    : IDisposable
{
    private readonly string _tempDir;

    public FormatRunnerNoWorkspaceBclFallbackTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-no-workspace-bcl-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    [Fact]
    public async Task ChainChop_Parity_For_Lowercase_Type_Alias()
    {
        // Fixture targeting RenderModelFor: a using alias with a LOWERCASE name
        // points to a BCL type (System.String). Chain-chop's casing heuristic
        // classifies the lowercase receiver as a value (would chop), while a
        // semantic model recognises `s` as a type symbol (would stay inline).
        // Under useWorkspace: true, BCL fallback resolves `s` → System.String →
        // type → inline. Under useWorkspace: false PRE-FIX, no model → heuristic
        // → value → chops. POST-FIX, BCL fallback runs in both modes → identical.
        //
        // The padded method signature + long literal arguments force csf's wrap
        // budget to engage chain-chop; without the padding the line would fit
        // inline and the classification would not affect output. If a future
        // change to csf's wrap budget makes this fixture no longer divergent
        // pre-fix, lengthen the padding (longer method name or larger literals)
        // until the chain crosses the wrap budget again.
        var fixturePath
            = await WriteFixtureAsync(
                "chainchop.cs",
                "using s = System.String;\n\nnamespace Foo;\n\npublic class Bar\n{\n    public string LongMethodNameThatPushesThingsOut(int padArg1, int padArg2, int padArg3)\n        => s.Concat(\"aaaaaaaaaaaaaaaaaaaaaaaaaa\", \"bbbbbbbbbbbbbbbbbbbbbbbbbb\");\n}\n");

        var (
            workspaceText,
            noWorkspaceText)
            = await FormatBothModesAsync(
                fixturePath);

        Assert
            .Equal(
                workspaceText,
                noWorkspaceText);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        if (Directory
            .Exists(
                _tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Rewriter_Parity_For_Unused_Usings_With_No_Csproj()
    {
        // Canary fixture from #203 / #206 — unused usings whose namespaces bind
        // clean against BCL fallback. UnusedUsingRewriter removes both under
        // semantic-aware mode; both sides MUST produce identical output post-fix.
        var fixturePath
            = await WriteFixtureAsync(
                "rewriter.cs",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n");

        var (
            workspaceText,
            noWorkspaceText)
            = await FormatBothModesAsync(
                fixturePath);

        Assert
            .Equal(
                workspaceText,
                noWorkspaceText);
    }

    private async Task<string> WriteFixtureAsync(
        string name,
        string source)
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    name);

        await File
            .WriteAllTextAsync(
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

        Assert
            .NotEqual(
                FormatStatus.Errored,
                workspaceResult
                    .Status);

        var noWorkspaceResult
            = await formatRunner
                .FormatAsync(
                    captureText: true,
                    checkOnly: true,
                    path: fixturePath,
                    useWorkspace: false);

        Assert
            .NotEqual(
                FormatStatus.Errored,
                noWorkspaceResult
                    .Status);

        Assert
            .NotNull(
                workspaceResult
                    .FormattedText);

        Assert
            .NotNull(
                noWorkspaceResult
                    .FormattedText);

        return (
            workspaceResult
                .FormattedText,
            noWorkspaceResult
                .FormattedText);
    }
}
