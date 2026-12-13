using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace.Loading;

/// <summary>
/// A process-wide cache of one <see cref="MetadataReference"/> per DLL path. Decoding
/// assembly metadata via <see cref="MetadataReference.CreateFromFile(string)"/> is the
/// dominant loader cost; caching by path means a DLL shared across many projects and
/// target frameworks is decoded exactly once per run.
/// </summary>
public static class MetadataReferenceCache
{
    private static readonly ConcurrentDictionary<string, MetadataReference>
        Cache
            = new(
                StringComparer.Ordinal);

    /// <summary>The cached metadata reference for <paramref name="dllPath"/>.</summary>
    public static MetadataReference Get(
        string dllPath)
        => Cache
            .GetOrAdd(
                dllPath,
                static path => MetadataReference.CreateFromFile(path));
}
