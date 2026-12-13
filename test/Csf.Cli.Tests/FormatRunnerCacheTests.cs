using Csf.Domain;
using Csf.Io;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Tests that <see cref="FormatRunner"/> consults the <see cref="FormatCache"/>:
/// a hit skips the per-file pipeline; with no cache the pipeline always runs; a
/// file containing a TODO marker bypasses the cache. Design doc
/// <c>docs/plans/</c>.
/// </summary>
public class FormatRunnerCacheTests
{
    [Fact]
    public async Task A_Cache_Hit_Skips_The_Pipeline_And_Serves_The_Stored_Output()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }\n");

            FormatCache formatCache
                = new();

            // Pre-poison the cache entry for this exact input. If FormatRunner
            // consults the cache it serves the sentinel and skips the pipeline
            // (the sentinel is not even valid C# — it would fail a real run).
            formatCache
                .Store(
                    file,
                    "SENTINEL\n",
                    FormatCache
                        .ComputeKey(
                            // new FormatRunner(formatCache) below uses the default config
                            // (no resolver) with member-reorder on, so the poison key must
                            // fold in that same fingerprint to be served on the hit path.
                            configFingerprint: CsfOptions
                                .Default
                                .ConfigFingerprint(
                                    memberReorderEnabled: true),
                            inputText: "class C { }\n",
                            useWorkspace: false));

            await new FormatRunner(
                formatCache)
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            Assert
                .Equal(
                    "SENTINEL\n",
                    File
                        .ReadAllText(
                            file));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public async Task A_File_With_A_Todo_Marker_Bypasses_The_Cache()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            const string source
                = "// TODO: later\nclass C { }\n";

            File
                .WriteAllText(
                    file,
                    source);

            FormatCache formatCache
                = new();

            // Poison the entry for this input. A marker-bearing file must
            // bypass the cache (its output depends on git blame), so the
            // sentinel is never served.
            formatCache
                .Store(
                    file,
                    "SENTINEL\n",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: CsfOptions
                                .Default
                                .ConfigFingerprint(
                                    memberReorderEnabled: true),
                            inputText: source,
                            useWorkspace: false));

            await new FormatRunner(
                formatCache)
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            Assert
                .DoesNotContain(
                    "SENTINEL",
                    File
                        .ReadAllText(
                            file));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public async Task With_No_Cache_The_Pipeline_Always_Runs()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }\n");

            // new FormatRunner() — no cache.
            var formatResult
                = await new FormatRunner()
                    .FormatAsync(
                        checkOnly: false,
                        path: file,
                        useWorkspace: false);

            Assert
                .NotEqual(
                    FormatStatus.Errored,
                    formatResult.Status);

            Assert
                .False(
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache")));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    private static string NewRepoDir()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-runner-cache-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        dir,
                        ".git"));

        return dir;
    }
}
