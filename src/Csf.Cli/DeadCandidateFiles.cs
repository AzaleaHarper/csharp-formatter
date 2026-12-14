using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Csf.Io;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Cli;

/// <summary>
/// The set of file paths whose project compilation holds an <c>unused_private_member</c> removal
/// candidate (<see cref="ProjectDeadCandidateAnalysis"/>), computed ONCE per
/// <see cref="WorkspaceModel"/> and MEMOIZED on it. The per-file rule short-circuits its
/// whole-compilation reachability/diagnostic work — the O(files²) cost — for any file ABSENT from
/// the set, so the two whole-compilation signals are paid a single time per workspace load instead
/// of once per file.
/// </summary>
/// <remarks>
/// <para>
/// The in-memory memo is keyed on the (immutable) <see cref="WorkspaceModel"/> instance via a
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>: the one-shot CLI builds a fresh model per run
/// (computed once), while the daemon's WARM session reuses ONE model across many requests — so the
/// analysis is paid once when the session loads, not once per request. Returns <c>null</c> when the
/// model is absent (single-file mode) or NOT fully sound, where the rule's own soundness floor
/// vetoes every removal anyway, so the optimization stays off and the full per-file path runs.
/// </para>
/// <para>
/// DISK LAYER (CLI overload). The analysis is a pure function of the loaded compilations, and the
/// whole-solution bind it pays (~seconds on the private corpus) recomputes an unchanged answer on every
/// one-shot run — so the CLI overload persists the result as a <see cref="FormatCache"/> auxiliary
/// entry, keyed on the workspace fingerprint (file set + contents + per-(project, TFM) shape)
/// EXTENDED with the compilation environment the fingerprint does not capture: each compilation's
/// preprocessor symbols and each metadata reference's (path, mtime, length). The entry lives in the
/// per-build-id cache directory, so a csf upgrade invalidates it like any per-file entry.
/// </para>
/// <para>
/// WHY A STALE HIT WOULD STILL BE SAFE (defense in depth — the key is designed to prevent one): the
/// set drives only a SKIP-vs-FULL-PATH decision in the rule. A file wrongly ABSENT loses a removal
/// it could have had (a kept member — the analysis's own documented safe direction); a file wrongly
/// PRESENT runs the rule's full per-file path, which decides removals from live compilations — so
/// output is still correct, just slower. No staleness mode can produce a wrong removal.
/// </para>
/// </remarks>
internal static class DeadCandidateFiles
{
    private const string AuxEntryName
        = "dead-candidates";

    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        IReadOnlySet<string>>
            Cache
                = new();

    /// <summary>
    /// Memo-only lookup (the daemon path): the warm session reuses one
    /// <see cref="WorkspaceModel"/> across requests, so the in-memory memo already
    /// amortizes the analysis and no disk round-trip is needed per request.
    /// </summary>
    public static IReadOnlySet<string>? For(
        WorkspaceModel? workspaceModel)
        => For(
            diskCache: null,
            diskCacheAnchorPath: null,
            workspaceFingerprint: null,
            workspaceModel: workspaceModel);

    /// <summary>
    /// Disk-backed lookup (the one-shot CLI path): consults the repo's
    /// <see cref="FormatCache"/> auxiliary entry before paying the whole-solution
    /// analysis, and stores a fresh result for the next run. Falls back to plain
    /// compute when any of <paramref name="diskCache"/>,
    /// <paramref name="diskCacheAnchorPath"/> or <paramref name="workspaceFingerprint"/>
    /// is null (<c>--no-cache</c>, no enclosing repo, or a not-fully-Sound workspace,
    /// which publishes no fingerprint).
    /// </summary>
    public static IReadOnlySet<string>? For(
        FormatCache? diskCache,
        string? diskCacheAnchorPath,
        string? workspaceFingerprint,
        WorkspaceModel? workspaceModel)
    {
        if (workspaceModel is null
            || !workspaceModel
                .IsFullySound)
        {
            return null;
        }

        return Cache
            .GetValue(
                workspaceModel,
                model =>
                    LoadOrCompute(
                        diskCache,
                        diskCacheAnchorPath,
                        workspaceFingerprint,
                        model));
    }

    private static HashSet<string> LoadOrCompute(
        FormatCache? diskCache,
        string? diskCacheAnchorPath,
        string? workspaceFingerprint,
        WorkspaceModel workspaceModel)
    {
        if (diskCache is null
            || diskCacheAnchorPath is null
            || workspaceFingerprint is null)
        {
            return Compute(
                workspaceModel);
        }

        var key
            = EnvironmentKey(
                workspaceFingerprint,
                workspaceModel);

        if (diskCache
                .TryGetAux(
                    diskCacheAnchorPath,
                    AuxEntryName,
                    key) is { } payload)
        {
            return ParsePayload(
                payload);
        }

        var deadCandidateFiles
            = Compute(
                workspaceModel);

        diskCache
            .StoreAux(
                diskCacheAnchorPath,
                AuxEntryName,
                key,
                string
                    .Join(
                        '\n',
                        deadCandidateFiles
                            .Order(
                                StringComparer.Ordinal)));

        return deadCandidateFiles;
    }

    private static HashSet<string> Compute(
        WorkspaceModel workspaceModel)
    {
        // Each compilation's analysis is independent and dominated by a whole-compilation
        // GetDiagnostics + reachability walk, so run them IN PARALLEL — that per-(project,TFM)
        // analysis is the work. Each writes its own slot; the union below is a cheap sequential
        // merge. Roslyn compilations are immutable and CompilationUsageIndex.ForCompilation memoizes
        // thread-safely, so distinct compilations never contend.
        var perCompilation
            = new IReadOnlySet<string>[workspaceModel.Compilations.Count];

        System
            .Threading
            .Tasks
            .Parallel
            .For(
                0,
                workspaceModel
                    .Compilations
                    .Count,
                index =>
                    perCompilation[index]
                        = ProjectDeadCandidateAnalysis
                            .FilesWithDeadCandidates(
                                workspaceModel.Compilations[index].Compilation));

        HashSet<string> deadCandidateFiles
            = new(
                StringComparer.Ordinal);

        foreach (var compilationCandidates in perCompilation)
        {
            deadCandidateFiles
                .UnionWith(
                    compilationCandidates);
        }

        return deadCandidateFiles;
    }

    // The aux-entry key: the workspace fingerprint (file set + contents + per-project
    // TFM/fidelity shape) extended with what the fingerprint deliberately does not
    // capture but the analysis's verdict can depend on — each compilation's
    // preprocessor symbols (a DefineConstants edit moves `#if` branches and with them
    // CS0169/CS0414 and reachability) and each metadata reference's identity as
    // (path, mtime, length) (a package bump moves the path; a rebuilt local DLL moves
    // mtime/length). Compilations iterate in WorkspaceModel's deterministically
    // sorted order, so the digest is stable for a stable environment.
    private static string EnvironmentKey(
        string workspaceFingerprint,
        WorkspaceModel workspaceModel)
    {
        using var incrementalHash
            = IncrementalHash
                .CreateHash(
                    HashAlgorithmName.SHA1);

        AppendText(
            incrementalHash,
            workspaceFingerprint);

        foreach (var projectCompilation in workspaceModel
                .Compilations)
        {
            AppendText(
                incrementalHash,
                projectCompilation
                    .Project
                    .ProjectFilePath);

            AppendText(
                incrementalHash,
                projectCompilation
                    .TargetFramework
                    .Moniker);

            AppendPreprocessorSymbols(
                projectCompilation.Compilation,
                incrementalHash);

            AppendMetadataReferences(
                projectCompilation.Compilation,
                incrementalHash);
        }

        return Convert
            .ToHexStringLower(
                incrementalHash.GetHashAndReset());
    }

    private static void AppendPreprocessorSymbols(
        CSharpCompilation compilation,
        IncrementalHash incrementalHash)
    {
        var cSharpParseOptions
            = compilation
                .SyntaxTrees
                .FirstOrDefault()
                ?.Options as CSharpParseOptions;

        if (cSharpParseOptions is null)
        {
            return;
        }

        foreach (var symbol in cSharpParseOptions
                .PreprocessorSymbolNames
                .Order(
                    StringComparer.Ordinal))
        {
            AppendText(
                incrementalHash,
                symbol);
        }
    }

    // Metadata (DLL) references only: in-set project references are
    // CompilationReferences, whose content the workspace fingerprint already covers
    // via their source file entries.
    private static void AppendMetadataReferences(
        CSharpCompilation compilation,
        IncrementalHash incrementalHash)
    {
        foreach (var referencePath in compilation
                .References
                .OfType<PortableExecutableReference>()
                .Select(reference => reference.FilePath)
                .Where(path => path is not null)
                .Order(
                    StringComparer.Ordinal))
        {
            AppendText(
                incrementalHash,
                referencePath!);

            AppendText(
                incrementalHash,
                ReferenceStamp(
                    referencePath!));
        }
    }

    private static void AppendText(
        IncrementalHash incrementalHash,
        string text)
    {
        incrementalHash
            .AppendData(
                Encoding
                    .UTF8
                    .GetBytes(
                        text));

        // Length-free separator so adjacent fields can never alias across a boundary.
        incrementalHash
            .AppendData(
                "\n"u8);
    }

    // The (mtime-ticks, length) stamp identifying a reference file's content at its
    // path. An unreadable/missing file yields a constant marker — the key then still
    // computes, and simply never matches a run where the file was readable.
    private static string ReferenceStamp(
        string referencePath)
    {
        try
        {
            System.IO.FileInfo fileInfo
                = new(
                    referencePath);

            return $"{fileInfo
                .LastWriteTimeUtc
                .Ticks}:{fileInfo
                .Length}";
        }
        catch (Exception exception)
        when (exception is System.IO.IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or System.Security.SecurityException)
        {
            return "unreadable";
        }
    }

    // The stored payload is the newline-joined sorted path list; empty payload =
    // empty set (a workspace with nothing dead — the common steady state).
    private static HashSet<string> ParsePayload(
        string payload)
        => payload
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(
                StringComparer.Ordinal);
}
