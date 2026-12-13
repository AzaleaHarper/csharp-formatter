using System.IO.Enumeration;

namespace Csf.Cli;

/// <summary>
/// Resolves command-line paths into the set of formattable files. Plan 1: only `.cs`.
/// Future plans add `.csx`, `.cshtml`, `.razor`.
/// </summary>
/// <remarks>
/// Each file is in the set once. A directory walk follows no symbolic link, to a directory
/// or to a file (git keeps a link, not what it points at), and the whole set is reduced to
/// one path per real file, the first path that reached it. 2026-12-13, on a larger
/// codebase: an npm workspace linked two project folders into <c>src/node_modules</c>; the
/// walk followed the links and handed csf both projects twice, and each copy formatted from
/// the original text was written over the parameter reorder made through the real path,
/// breaking the build (an interface and its implementation left in different orders, calls
/// in the old one).
/// </remarks>
public static class FileDiscovery
{
    // Directories a walk never enters. bin and obj: MSBuild output directories. Files under
    // these (auto-generated AssemblyInfo, GlobalUsings, the source generator's emitted .cs,
    // the NuGet restore markers) are regenerated on every build and must never be formatted:
    // reformatting them is wasted work AND can break the build (e.g. a generated
    // `[assembly: …]` const-interpolated-string that only compiles under the project's
    // effective LangVersion, which csf doesn't re-derive). `dotnet format` excludes these for
    // the same reason. node_modules: npm's dependency tree, other people's code (some
    // packages ship C#), and where an npm workspace links the repository's own folders. The
    // directory a walk starts from is not checked: `csf ~/bin/project` finds its files.
    private static readonly string[] ExcludedDirectoryNames =
    [
        "bin",
        "node_modules",
        "obj",
    ];

    // The platform's rule, as the walk's "*.cs" pattern applied it before: case ignored on
    // Windows and macOS, kept elsewhere (MSBuild's globs on Linux take no Foo.CS either).
    private static readonly bool PlatformIgnoresCase
        = OperatingSystem.IsWindows()
            || OperatingSystem.IsMacOS();

    private static readonly string[] SupportedExtensions =
    [
        ".cs"
    ];

    // As the SearchOption overload walked: hidden entries included, an inaccessible directory
    // an error. The predicates in SupportedFilesUnder leave out links and excluded directories.
    private static readonly EnumerationOptions WalkOptions
        = new()
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            RecurseSubdirectories = true,
        };

    public static IEnumerable<string> Discover(
        IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            yield break;
        }

        RealPaths realPaths
            = new();

        foreach (var path in paths)
        {
            foreach (var file in FilesFor(path))
            {
                if (realPaths.IsFirst(file))
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<string> FilesFor(
        string path)
    {
        if (File.Exists(path))
        {
            // An explicitly-named file is always honoured, even under bin/obj or through a
            // link — the directory skips apply only to recursive directory enumeration.
            if (IsSupported(path))
            {
                yield return Path.GetFullPath(path);
            }

            yield break;
        }

        if (Directory.Exists(path))
        {
            foreach (var found in SupportedFilesUnder(path))
            {
                yield return found;
            }

            yield break;
        }

        throw new FileNotFoundException(
            $"Path not found: {path}");
    }

    private static bool IsSupported(
        string path)
        => SupportedExtensions
            .Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static FileSystemEnumerable<string> SupportedFilesUnder(
        string directory)
        => new FileSystemEnumerable<string>(
            directory,
            static (ref FileSystemEntry entry) => entry.ToFullPath(),
            WalkOptions)
        {
            ShouldIncludePredicate
                = static (ref FileSystemEntry entry) =>
                    !entry
                        .IsDirectory
                    && IsWalkedSourceName(
                        entry.FileName)
                    && !IsLink(
                        ref entry),
            ShouldRecursePredicate
                = static (ref FileSystemEntry entry) =>
                    !IsExcludedDirectoryName(
                        entry.FileName)
                    && !IsLink(
                        ref entry),
        };

    private static bool IsWalkedSourceName(
        ReadOnlySpan<char> name)
    {
        var comparison
            = PlatformIgnoresCase
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        foreach (var ext in SupportedExtensions)
        {
            if (name.EndsWith(ext, comparison))
            {
                return true;
            }
        }

        return false;
    }

    // A symbolic link, or on Windows a junction. Only a reparse point is asked for its target,
    // and one that has none stays in: on Windows a file OneDrive syncs is a reparse point, and
    // it is an ordinary file to format.
    private static bool IsLink(
        ref FileSystemEntry entry)
        => (entry.Attributes & FileAttributes.ReparsePoint) != 0
            && entry
                .ToFileSystemInfo()
                .LinkTarget is not null;

    private static bool IsExcludedDirectoryName(
        ReadOnlySpan<char> name)
    {
        foreach (var excluded in ExcludedDirectoryNames)
        {
            if (name.Equals(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // A file's real path: every symbolic link on the way to it resolved. Directories are
    // remembered, so a walk of thousands of files resolves each directory once.
    private sealed class RealPaths
    {
        // Links resolved within links: past this many, a path is taken as written.
        private const int MaxLinkDepth
            = 40;

        private static readonly StringComparer PathComparer
            = OperatingSystem.IsWindows()
                || OperatingSystem.IsMacOS()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;

        private readonly Dictionary<string, string> _realDirectories
            = new(
                PathComparer);

        private readonly HashSet<string> _seen
            = new(
                PathComparer);

        public bool IsFirst(
            string fullPath)
            => _seen
                .Add(
                    RealPath(
                        0,
                        fullPath));

        private string RealPath(
            int depth,
            string fullPath)
        {
            var parent
                = Path
                    .GetDirectoryName(
                        fullPath);

            if (parent is null)
            {
                return fullPath;
            }

            var underRealParent
                = Path
                    .Combine(
                        RealDirectory(
                            depth,
                            parent),
                        Path
                            .GetFileName(
                                fullPath));

            return LinkTarget(
                depth,
                underRealParent)
                ?? underRealParent;
        }

        private string RealDirectory(
            int depth,
            string directory)
        {
            if (_realDirectories.TryGetValue(directory, out var known))
            {
                return known;
            }

            var real
                = RealPath(
                    depth,
                    directory);

            _realDirectories[directory]
                = real;

            return real;
        }

        // The real path of what a link finally points at; null when the path is no link, or
        // when its target cannot be read (a loop of links, a vanished file).
        private string? LinkTarget(
            int depth,
            string path)
        {
            if (depth >= MaxLinkDepth)
            {
                return null;
            }

            try
            {
                FileSystemInfo info
                    = Directory
                        .Exists(
                            path)
                        ? new DirectoryInfo(
                            path)
                        : new FileInfo(
                            path);

                if (info
                        .LinkTarget is null)
                {
                    return null;
                }

                var target
                    = info
                        .ResolveLinkTarget(
                            returnFinalTarget: true);

                return target is null
                    ? null
                    : RealPath(
                        depth + 1,
                        Path
                            .GetFullPath(
                                target.FullName));
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
