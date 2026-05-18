using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Csf.Io;

/// <summary>
/// On-disk input→output format cache. A file whose exact pipeline input was
/// already formatted by this csf build is served from <c>.csf-cache/</c> at its
/// git repo root instead of re-running the per-file pipeline. Best-effort —
/// every failure mode degrades to a normal format run. Design doc:
/// <c>docs/plans/</c>.
/// </summary>
public sealed class FormatCache
{
    // The csf build identity — the assembly's module version id. Under
    // deterministic builds it is content-derived; either way it changes when
    // the build changes, so a formatter change invalidates the cache.
    private static readonly Guid BuildId
        = typeof(FormatCache)
            .Assembly
            .ManifestModule
            .ModuleVersionId;

    private static readonly string BuildIdText
        = BuildId
            .ToString(
                "N");

    private readonly ConcurrentDictionary<string, bool> _preparedRepoRoots = new();

    private readonly ConcurrentDictionary<string, string?> _repoRootByDirectory = new();

    /// <summary>
    /// The 40-character lowercase-hex SHA-1 of the build id, the workspace-mode
    /// flag, and the pipeline input — the three things a file's formatted
    /// output depends on. SHA-1 is used for speed, not security; its 160-bit
    /// space rules out accidental collisions at any realistic cache size.
    /// </summary>
    public static string ComputeKey(
        string inputText,
        bool useWorkspace)
    {
        using var incrementalHash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA1);

        incrementalHash
            .AppendData(
                BuildId
                .ToByteArray());

        incrementalHash
            .AppendData(
                [
                useWorkspace
                    ? (byte)1
                    : (byte)0]);

        incrementalHash
            .AppendData(
                Encoding
                .UTF8
                .GetBytes(
                    inputText));

        return Convert.ToHexStringLower(
            incrementalHash
                .GetHashAndReset());
    }

    /// <summary>
    /// The cached formatted output for <paramref name="filePath"/> at
    /// <paramref name="key"/>, or null on a miss or when the cache is
    /// unavailable.
    /// </summary>
    public string? TryGet(
        string filePath,
        string key)
    {
        try
        {
            var entryPath = EntryPath(
                filePath,
                key);

            return entryPath is not null && File.Exists(entryPath)
                ? File.ReadAllText(
                    entryPath)
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Stores <paramref name="formatted"/> as the cache entry for
    /// <paramref name="filePath"/> at <paramref name="key"/>. Best-effort.
    /// </summary>
    public void Store(
        string filePath,
        string formatted,
        string key)
    {
        try
        {
            var entryPath = EntryPath(
                filePath,
                key);

            if (entryPath is null)
            {
                return;
            }

            // Write to a temp file then move, so a parallel reader never sees a
            // torn entry. Move is atomic within a directory.
            var tempPath = $"{entryPath}.tmp.{Guid.NewGuid():N}";

            File.WriteAllText(
                tempPath,
                formatted);

            File.Move(
                tempPath,
                entryPath,
                overwrite: true);
        }
        catch
        {
            // Best-effort — a failed Store just means a future miss.

        }
    }

    /// <summary>Deletes the <c>.csf-cache</c> of the repo containing <paramref name="filePath"/>.</summary>
    public static void Clear(
        string filePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(
                Path.GetFullPath(
                    filePath));

            var repoRoot
                = directory is null
                    ? null
                    : WalkUpForGitRoot(
                        directory);

            if (repoRoot is null)
            {
                return;
            }

            var cacheDirectory = Path.Combine(
                repoRoot,
                ".csf-cache");

            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(
                    cacheDirectory,
                    recursive: true);
            }
        }
        catch
        {
            // Best-effort.

        }
    }

    private string? EntryPath(
        string filePath,
        string key)
    {
        var repoRoot = ResolveRepoRoot(
            filePath);

        if (repoRoot is null)
        {
            return null;
        }

        _preparedRepoRoots
            .GetOrAdd(
                repoRoot,
                root =>
                {
                    PrepareRepoRoot(
                        root);

                    return true;
                });

        return Path.Combine(
            repoRoot,
            ".csf-cache",
            BuildIdText,
            key);
    }

    private static void PrepareRepoRoot(
        string repoRoot)
    {
        var cacheDirectory = Path.Combine(
            repoRoot,
            ".csf-cache");

        Directory.CreateDirectory(
            Path.Combine(
                cacheDirectory,
                BuildIdText));

        var gitignore = Path.Combine(
            cacheDirectory,
            ".gitignore");

        if (!File.Exists(
            gitignore))
        {
            File.WriteAllText(
                gitignore,
                "*\n");
        }

        // Drop entries from every other csf build.
        foreach (var versionDirectory in Directory.EnumerateDirectories(cacheDirectory))
        {
            if (!string.Equals(
                Path.GetFileName(
                    versionDirectory),
                BuildIdText,
                StringComparison.Ordinal))
            {
                Directory.Delete(
                    versionDirectory,
                    recursive: true);
            }
        }
    }

    private string? ResolveRepoRoot(
        string filePath)
    {
        var directory = Path.GetDirectoryName(
            Path.GetFullPath(
                filePath));

        return directory is null
            ? null
            : _repoRootByDirectory
                .GetOrAdd(
                    directory,
                    WalkUpForGitRoot);
    }

    private static string? WalkUpForGitRoot(
        string startDirectory)
    {
        for (
            string? directory = startDirectory;
            directory is not null;
            directory = Path.GetDirectoryName(directory))
        {
            if (Directory.Exists(Path.Combine(directory, ".git"))
                || File.Exists(Path.Combine(directory, ".git")))
            {
                return directory;
            }
        }

        return null;
    }
}
