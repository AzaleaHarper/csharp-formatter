using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Csf.Domain;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The files a warm session found clean (formatted, nothing to change), each with the
/// <see cref="CleanFileKey"/> that names every input its format read, so that a later run over
/// the same inputs skips the file instead of formatting it again. One per session, reached as
/// <see cref="WorkspaceAnalysisCache.CleanFiles"/>; a run in its own process has none.
/// <para>
/// An entry is taken only under the very same key: the same bytes, the same resolved settings,
/// the same build, and the same compilation instances the file is bound in. A session refresh
/// (<see cref="WorkspaceModel.WithRewrittenFiles"/>) keeps every compilation outside the reverse
/// cone of the edited files as the same instance, so their files still hit; the cone's files
/// miss. A load makes every compilation anew, and the session clears the memo then.
/// </para>
/// <para>
/// A file whose format reads anything the key does not name is never recorded: a file with a
/// removal candidate for <c>unused_private_member</c> (the rule reads the string literals of
/// every compilation of the run) and a file with a TODO marker (the author tag reads
/// <c>git blame</c>). The caller decides that (<see cref="Covers"/>).
/// </para>
/// </summary>
public sealed class CleanFileMemo
{
    private readonly ConcurrentDictionary<string, Entry> _byPath
        = new(
            StringComparer.Ordinal);

    // One token per compilation instance, given on first sight and gone with the instance: a
    // rebuilt compilation is a new instance and gets a new token.
    private readonly ConditionalWeakTable<Compilation, string> _tokens
        = new();

    /// <summary>How many files are recorded clean.</summary>
    public int Count
        => _byPath
            .Count;

    /// <summary>How many files the last run recorded clean.</summary>
    public int LastRecordedCount { get; private set; }

    /// <summary>How many files the last run skipped as known clean.</summary>
    public int LastSkippedCount { get; private set; }

    /// <summary>Forgets every file; the session calls this when it loads the workspace anew.</summary>
    public void Clear()
        => _byPath
            .Clear();

    /// <summary>
    /// The identity of the <paramref name="compilations"/> a file is bound in, as the key
    /// names it: the token of each instance, in model order; empty for a file no compilation
    /// parses (it binds against the fallback compilation alone).
    /// </summary>
    public string CompilationIdentityOf(
        IReadOnlyList<ProjectCompilation> compilations)
        => string
            .Join(
                ',',
                compilations
                    .Select(
                        projectCompilation =>
                            _tokens
                                .GetValue(
                                    projectCompilation.Compilation,
                                    _ =>
                                        Guid
                                            .NewGuid()
                                            .ToString(
                                                "N"))));

    /// <summary>
    /// Names a file's bytes: a hash of its decoded <paramref name="text"/> with the
    /// <paramref name="encoding"/> the reader detected (the decode is injective, so two files
    /// with the same hash and encoding hold the same bytes, up to a collision of SHA-256).
    /// </summary>
    public static string ContentHashOf(
        string encoding,
        string text)
        => $"{encoding}:{Convert
            .ToHexString(
                SHA256
                    .HashData(
                        MemoryMarshal
                            .AsBytes(
                                text.AsSpan())))}";

    /// <summary>
    /// Whether a file whose format read <paramref name="text"/> may be recorded: not when it
    /// holds a removal candidate (<paramref name="hasDeadMemberCandidates"/>: the rule then
    /// reads the string literals of every compilation of the run), and not when it holds a TODO
    /// marker (the author tag reads <c>git blame</c>).
    /// </summary>
    public static bool Covers(
        bool hasDeadMemberCandidates,
        string text)
        => !hasDeadMemberCandidates
            && !Csf
                .Layout
                .Rewriters
                .TodoAuthorRewriter
                .ContainsMarker(
                    text);

    /// <summary>
    /// Whether <paramref name="path"/> was recorded clean under exactly <paramref name="key"/>;
    /// <paramref name="warnings"/> is what that run said about the file, to say again.
    /// </summary>
    public bool IsKnownClean(
        string path,
        CleanFileKey key,
        out IReadOnlyList<string> warnings)
    {
        if (_byPath
                .TryGetValue(
                    path,
                    out var entry)
            && entry.Key == key)
        {
            warnings
                = entry
                    .Warnings;

            return true;
        }

        warnings
            = [];

        return false;
    }

    /// <summary>Records <paramref name="path"/> as clean under <paramref name="key"/>.</summary>
    public void Record(
        string path,
        CleanFileKey key,
        IReadOnlyList<string> warnings)
        => _byPath[path] = new Entry(key, warnings);

    /// <summary>What the run that just ended did with the memo, for the daemon's log and tests.</summary>
    public void RecordRun(
        int recordedCount,
        int skippedCount)
    {
        LastRecordedCount
            = recordedCount;

        LastSkippedCount
            = skippedCount;
    }

    /// <summary>
    /// Names the settings a file's format reads: its resolved <paramref name="csfOptions"/>
    /// (every field, the raw keys included, as <c>GeneratedCode</c> reads them) and the run's
    /// member-reorder switch. Deterministic: sets and maps are written in ordinal order.
    /// </summary>
    public static string SettingsFingerprintOf(
        CsfOptions csfOptions,
        bool memberReorderEnabled)
    {
        StringBuilder fingerprint
            = new();

        fingerprint
            .Append(
                "rules=")
            .AppendJoin(
                ',',
                csfOptions
                    .DisabledRuleIds
                    .Order(
                        StringComparer.Ordinal))
            .Append(
                '\n');

        foreach (var (key, value) in csfOptions
                .RawKeys
                .OrderBy(
                    pair => pair.Key,
                    StringComparer.Ordinal))
        {
            fingerprint
                .Append(
                    "key:")
                .Append(
                    key)
                .Append(
                    '=')
                .Append(
                    value)
                .Append(
                    '\n');
        }

        fingerprint
            .Append(
                CultureInfo.InvariantCulture,
                $"members={csfOptions.ReorderMembers}\n")
            .Append(
                CultureInfo.InvariantCulture,
                $"parameters={csfOptions.ReorderParameters}\n")
            .Append(
                CultureInfo.InvariantCulture,
                $"groups={csfOptions.SeparateImportDirectiveGroups}\n")
            .Append(
                CultureInfo.InvariantCulture,
                $"systemFirst={csfOptions.SortSystemDirectivesFirst}\n")
            .Append(
                CultureInfo.InvariantCulture,
                $"whitespace={csfOptions.Whitespace}\n")
            .Append(
                CultureInfo.InvariantCulture,
                $"runMembers={memberReorderEnabled}");

        return fingerprint
            .ToString();
    }

    private sealed record Entry(
        CleanFileKey Key,
        IReadOnlyList<string> Warnings);
}

/// <summary>
/// Every input a file's format read, as the memo compares it: the build
/// (<paramref name="BuildIdentity"/>), the compilation instances the file is bound in
/// (<paramref name="CompilationIdentity"/>, see <see cref="CleanFileMemo.CompilationIdentityOf"/>),
/// the file's bytes (<paramref name="ContentHash"/>) and its resolved settings
/// (<paramref name="SettingsFingerprint"/>). Two keys are equal when every part is.
/// </summary>
public sealed record CleanFileKey(
    Guid BuildIdentity,
    string CompilationIdentity,
    string ContentHash,
    string SettingsFingerprint);
