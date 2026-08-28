using System.Collections.Concurrent;
using System.Reflection;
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
    // The csf build identity that namespaces the cache key and the on-disk entry
    // directory. It MUST change whenever ANY assembly that affects formatted
    // output changes, or stale output is served. Csf.Io cannot see the higher
    // formatting assemblies (Csf.Layout / Csf.Render / Csf.Workspace), and a
    // deterministic build leaves Csf.Io's own MVID unchanged when only those
    // change — so the composition root sets the real identity once at startup via
    // UseBuildIdentity(BuildIdentityOf(...)). The default below (this assembly's
    // MVID) is the fallback for unit tests and simple callers.
    private static Guid _buildId
        = typeof(FormatCache)
            .Assembly
            .ManifestModule
            .ModuleVersionId;

    private static string _buildIdText
        = _buildId
            .ToString(
                "N");

    /// <summary>
    /// Records the running csf build's identity, computed by the composition root
    /// from <see cref="BuildIdentityOf"/> over every formatting assembly. Must be
    /// called once at startup, before any cache operation — not safe to change
    /// concurrently with formatting.
    /// </summary>
    public static void UseBuildIdentity(
        Guid identity)
    {
        _buildId
            = identity;

        _buildIdText
            = identity
                .ToString(
                    "N");
    }

    /// <summary>
    /// A single identity derived from the module-version ids of <paramref
    /// name="formattingAssemblies"/>. Order-independent; stable for a given built
    /// set and different when any assembly is rebuilt with changed content
    /// (deterministic builds make the MVID content-derived).
    /// </summary>
    public static Guid BuildIdentityOf(
        params Assembly[] formattingAssemblies)
    {
        using var incrementalHash
            = IncrementalHash
                .CreateHash(
                    HashAlgorithmName.SHA1);

        foreach (var moduleVersionId in formattingAssemblies
                .Select(
                    assembly =>
                        assembly
                            .ManifestModule
                            .ModuleVersionId)
                .OrderBy(guid => guid))
        {
            incrementalHash
                .AppendData(
                    moduleVersionId.ToByteArray());
        }

        // The leading 16 bytes of the SHA-1 digest form the identity Guid.
        return new Guid(
            incrementalHash
                .GetHashAndReset()
                .AsSpan(
                    0,
                    16));
    }

    private readonly ConcurrentDictionary<string, bool> _preparedRepoRoots
        = new();

    private readonly ConcurrentDictionary<string, string?> _repoRootByDirectory
        = new();

    /// <summary>
    /// The 40-character lowercase-hex SHA-1 of the build id, the workspace-mode
    /// flag, the resolved <c>.editorconfig</c> <paramref name="configFingerprint"/>,
    /// and the pipeline input — the four things a file's formatted output depends
    /// on. The fingerprint is included so a config edit invalidates stale cached
    /// output (without it, a <c>.editorconfig</c> change served a stale hit). SHA-1
    /// is used for speed, not security; its 160-bit space rules out accidental
    /// collisions at any realistic cache size.
    /// </summary>
    public static string ComputeKey(
        string configFingerprint,
        string inputText,
        bool useWorkspace,
        string? workspaceFingerprint = null)
    {
        // Today's segment ordering — preserved byte-for-byte when workspaceFingerprint is
        // null, so existing on-disk entries still hit after this change ships.
        var todaysSegments
            = new[]
            {
                _buildId
                    .ToByteArray(),
                new[]
                {
                    useWorkspace
                        ? (byte)1
                        : (byte)0
                },
                Encoding
                    .UTF8
                    .GetBytes(
                        configFingerprint),
                Encoding
                    .UTF8
                    .GetBytes(
                        inputText),
            };

        if (workspaceFingerprint is null)
        {
            return Sha1Hex(
                todaysSegments);
        }

        // CrossFile rule enabled — extend the key. Append the fingerprint as the trailing
        // segment so it cannot collide with any other segment.
        return Sha1Hex(
            [
                ..todaysSegments,
                Encoding
                    .UTF8
                    .GetBytes(
                        workspaceFingerprint),
            ]);
    }

    /// <summary>The 40-char lowercase-hex SHA-1 of the concatenated segments.</summary>
    private static string Sha1Hex(
        params byte[][] segments)
    {
        using var incrementalHash
            = IncrementalHash
                .CreateHash(
                    HashAlgorithmName.SHA1);

        foreach (var segment in segments)
        {
            incrementalHash
                .AppendData(
                    segment);
        }

        return Convert
            .ToHexStringLower(
                incrementalHash.GetHashAndReset());
    }

    /// <summary>
    /// The cached formatted output for <paramref name="filePath"/> when its one
    /// entry holds exactly <paramref name="key"/>; null on a miss, a superseded
    /// entry, or when the cache is unavailable.
    /// </summary>
    public string? TryGet(
        string filePath,
        string key)
    {
        try
        {
            var entryPath
                = EntryPath(
                    filePath);

            if (entryPath is null
                || !File
                    .Exists(
                        entryPath))
            {
                return null;
            }

            // Entry envelope: the content key on the first line, the formatted
            // output after the first newline.
            var entry
                = File
                    .ReadAllText(
                        entryPath);

            var firstNewline
                = entry
                    .IndexOf(
                        '\n');

            return firstNewline >= 0
                && entry[..firstNewline] == key
                ? entry[(firstNewline + 1)..]
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Stores <paramref name="formatted"/> as the one cache entry for
    /// <paramref name="filePath"/>, overwriting whatever content was cached for
    /// it before — so each file holds exactly one live entry. Best-effort.
    /// </summary>
    public void Store(
        string filePath,
        string formatted,
        string key)
    {
        try
        {
            var entryPath
                = EntryPath(
                    filePath);

            if (entryPath is null)
            {
                return;
            }

            // Write to a temp file then move, so a parallel reader never sees a
            // torn entry. Move is atomic within a directory; overwrite: true
            // supersedes the file's previous entry.
            var tempPath
                = $"{entryPath}.tmp.{Guid.NewGuid():N}";

            File
                .WriteAllText(
                    tempPath,
                    $"{key}\n{formatted}");

            File
                .Move(
                    tempPath,
                    entryPath,
                    overwrite: true);
        }
        catch
        {
            // Best-effort — a failed Store just means a future miss.

        }
    }

    /// <summary>
    /// The cached auxiliary payload named <paramref name="auxName"/> for the repo
    /// containing <paramref name="anchorPath"/>, when its entry holds exactly
    /// <paramref name="key"/>; null on a miss, a superseded entry, or when the cache
    /// is unavailable (no enclosing git repo). Auxiliary entries are run-level
    /// artifacts derived from the whole workspace (e.g. the dead-candidate file
    /// set) rather than one file's output; they share the per-build-id entry
    /// directory, so a csf upgrade invalidates them exactly like per-file entries.
    /// </summary>
    public string? TryGetAux(
        string anchorPath,
        string auxName,
        string key)
    {
        try
        {
            var entryPath
                = AuxEntryPath(
                    anchorPath,
                    auxName);

            if (entryPath is null
                || !File
                    .Exists(
                        entryPath))
            {
                return null;
            }

            var entry
                = File
                    .ReadAllText(
                        entryPath);

            var firstNewline
                = entry
                    .IndexOf(
                        '\n');

            return firstNewline >= 0
                && entry[..firstNewline] == key
                ? entry[(firstNewline + 1)..]
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Stores <paramref name="payload"/> as the one auxiliary entry named
    /// <paramref name="auxName"/> for the repo containing <paramref name="anchorPath"/>,
    /// superseding any previous entry. Best-effort, same envelope and atomic-move
    /// discipline as <see cref="Store"/>.
    /// </summary>
    public void StoreAux(
        string anchorPath,
        string auxName,
        string key,
        string payload)
    {
        try
        {
            var entryPath
                = AuxEntryPath(
                    anchorPath,
                    auxName);

            if (entryPath is null)
            {
                return;
            }

            var tempPath
                = $"{entryPath}.tmp.{Guid.NewGuid():N}";

            File
                .WriteAllText(
                    tempPath,
                    $"{key}\n{payload}");

            File
                .Move(
                    tempPath,
                    entryPath,
                    overwrite: true);
        }
        catch
        {
            // Best-effort — a failed Store just means a future miss.

        }
    }

    // The path of the repo-level auxiliary entry `auxName` for the repo containing
    // `anchorPath`, or null when the anchor is not in a git repository. Lives in the
    // same per-build-id directory as the per-file entries (PrepareRepoRoot has run by
    // the time the path is returned), named `aux-<name>` — the per-file entries are
    // 40-char hex hashes, so the `aux-` prefix can never collide with them.
    private string? AuxEntryPath(
        string anchorPath,
        string auxName)
    {
        var repoRoot
            = ResolveRepoRoot(
                anchorPath);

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

        return Path
            .Combine(
                repoRoot,
                ".csf-cache",
                _buildIdText,
                $"aux-{auxName}");
    }

    /// <summary>
    /// Deletes the <c>.csf-cache</c> of the repo containing <paramref name="path"/>
    /// — which may be a file or a directory (e.g. the repo root for
    /// <c>csf --clear-cache .</c>).
    /// </summary>
    public static void Clear(
        string path)
    {
        try
        {
            var repoRoot
                = WalkUpForGitRoot(
                    StartDirectory(
                        path));

            if (repoRoot is null)
            {
                return;
            }

            var cacheDirectory
                = Path
                    .Combine(
                        repoRoot,
                        ".csf-cache");

            if (Directory.Exists(cacheDirectory))
            {
                Directory
                    .Delete(
                        cacheDirectory,
                        recursive: true);
            }
        }
        catch
        {
            // Best-effort.

        }
    }

    /// <summary>
    /// The directory to begin a <c>.git</c> walk-up from: <paramref name="path"/>
    /// itself when it is a directory, otherwise its containing directory.
    /// </summary>
    private static string StartDirectory(
        string path)
    {
        var fullPath
            = Path
                .GetFullPath(
                    path);

        return Directory
            .Exists(
                fullPath)
            ? fullPath
            : Path.GetDirectoryName(fullPath) ?? fullPath;
    }

    /// <summary>
    /// The path of <paramref name="filePath"/>'s single cache entry — one per
    /// file, named by a hash of its repo-relative path — or null when the file
    /// is not in a git repository.
    /// </summary>
    private string? EntryPath(
        string filePath)
    {
        var repoRoot
            = ResolveRepoRoot(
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

        var relativePath
            = Path
                .GetRelativePath(
                    repoRoot,
                    Path
                        .GetFullPath(
                            filePath));

        return Path
            .Combine(
                repoRoot,
                ".csf-cache",
                _buildIdText,
                Sha1Hex(
                    Encoding
                        .UTF8
                        .GetBytes(
                            relativePath)));
    }

    private static void PrepareRepoRoot(
        string repoRoot)
    {
        var cacheDirectory
            = Path
                .Combine(
                    repoRoot,
                    ".csf-cache");

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        cacheDirectory,
                        _buildIdText));

        var gitignore
            = Path
                .Combine(
                    cacheDirectory,
                    ".gitignore");

        if (!File
            .Exists(
                gitignore))
        {
            File
                .WriteAllText(
                    gitignore,
                    "*\n");
        }

        // Drop entries from every other csf build.
        foreach (var versionDirectory in Directory
                .EnumerateDirectories(
                    cacheDirectory))
        {
            if (!string
                .Equals(
                    Path
                        .GetFileName(
                            versionDirectory),
                    _buildIdText,
                    StringComparison.Ordinal))
            {
                Directory
                    .Delete(
                        versionDirectory,
                        recursive: true);
            }
        }
    }

    private string? ResolveRepoRoot(
        string filePath)
    {
        var directory
            = Path
                .GetDirectoryName(
                    Path
                        .GetFullPath(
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
            directory
                = Path
                    .GetDirectoryName(
                        directory))
        {
            if (Directory
                    .Exists(
                        Path
                            .Combine(
                                directory,
                                ".git"))
                || File
                    .Exists(
                        Path
                            .Combine(
                                directory,
                                ".git")))
            {
                return directory;
            }
        }

        return null;
    }
}
