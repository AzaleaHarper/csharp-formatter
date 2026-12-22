using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace.Loading;

/// <summary>
/// A process-wide cache of one <see cref="MetadataReference"/> per DLL. Decoding assembly
/// metadata via <see cref="MetadataReference.CreateFromFile(string)"/> is the dominant loader
/// cost; caching means a DLL shared across many projects and target frameworks is decoded once.
/// An entry is keyed by the DLL's path and remembers the file's write time and length, so a DLL
/// rebuilt in place (a project reference's output, a package restored again) is decoded afresh:
/// the daemon serves many runs from one process, and a run must see the DLL as it is now.
/// </summary>
public static class MetadataReferenceCache
{
    private static readonly ConcurrentDictionary<string, Entry> Cache
        = new(
            StringComparer.Ordinal);

    /// <summary>The cached metadata reference for <paramref name="dllPath"/> as the file is now.</summary>
    public static MetadataReference Get(
        string dllPath)
    {
        FileInfo fileInfo
            = new(
                dllPath);

        FileStamp stamp
            = new(
                fileInfo
                    .LastWriteTimeUtc
                    .Ticks,
                fileInfo.Length);

        return Cache
            .AddOrUpdate(
                dllPath,
                static (path,
                        current) => Entry.Decode(
                            path,
                            current),
                static (path,
                        existing,
                        current) => existing.Stamp == current
                            ? existing
                            : Entry.Decode(
                                path,
                                current),
                stamp)
            .Reference;
    }

    private sealed record Entry(
        FileStamp Stamp,
        MetadataReference Reference)
    {
        public static Entry Decode(
            string path,
            FileStamp stamp)
            => new(
                stamp,
                MetadataReference.CreateFromFile(
                    path));
    }

    /// <summary>What identifies a DLL's content without reading it: its write time and length.</summary>
    private readonly record struct FileStamp(
        long LastWriteUtcTicks,
        long Length);
}
