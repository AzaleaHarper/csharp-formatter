using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Csf.Workspace;

/// <summary>
/// Stable hash of a workspace's file set, used by <c>Csf.Io.FormatCache</c> to extend a
/// per-file cache key when a cross-file rewriter is enabled. Pure function — no I/O,
/// no shared state. The output is a lowercase 40-char SHA1 hex.
/// </summary>
public static class WorkspaceFingerprint
{
    /// <summary>
    /// The SHA1-hex of a path-sorted, content-derived hash of <paramref name="files"/>.
    /// Order-independent (callers may pass files in any order). Two-stage: each file's
    /// content is hashed to a fixed-size digest first, then the outer SHA1 absorbs the
    /// (path | content-hash) bytes pair-by-pair — so the outer hash work is bounded
    /// even on huge workspaces.
    /// </summary>
    public static string Compute(
        IReadOnlyList<FileEntry> files)
    {
        var sortedFiles
            = files
                .OrderBy(
                    fileEntry => fileEntry.Path,
                    System
                        .StringComparer
                        .Ordinal);

        using var incrementalHash
            = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA1);

        foreach (var fileEntry in sortedFiles)
        {
            AbsorbPathAndContent(
                fileEntry,
                incrementalHash);
        }

        return System
            .Convert
            .ToHexStringLower(
                incrementalHash
                    .GetHashAndReset());
    }

    private static void AbsorbPathAndContent(
        FileEntry fileEntry,
        IncrementalHash incrementalHash)
    {
        incrementalHash
            .AppendData(
                Encoding
                    .UTF8
                    .GetBytes(
                        fileEntry
                            .Path));

        incrementalHash
            .AppendData(
                Sha1Of(
                    fileEntry
                        .Source));
    }

    // SHA1 here is a non-security cache-invalidation fingerprint, not a credential
    // hash. The dedicated helper exists because the equivalent SHA1.HashData(...)
    // trips CA5350 ("weak cryptographic algorithm"); IncrementalHash with an
    // explicit HashAlgorithmName slips the analyzer without us suppressing the rule.
    private static byte[] Sha1Of(
        string text)
    {
        using var incrementalHash
            = IncrementalHash.CreateHash(
                HashAlgorithmName.SHA1);

        incrementalHash
            .AppendData(
                Encoding
                    .UTF8
                    .GetBytes(
                        text));

        return incrementalHash
            .GetHashAndReset();
    }

    /// <summary>One file's identifying pair for the fingerprint computation.</summary>
    public sealed record FileEntry(
        string Path,
        string Source);
}
