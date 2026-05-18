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
}
