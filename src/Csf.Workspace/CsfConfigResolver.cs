using System.Collections.Concurrent;
using System.Collections.Immutable;
using Csf.Domain;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Discovers the <c>.editorconfig</c> files governing a scope, builds ONE Roslyn
/// <see cref="AnalyzerConfigSet"/>, and resolves any source file's keys into a plain
/// <see cref="CsfOptions"/>. Section-glob matching and nearest-wins inheritance are delegated
/// to Roslyn; this type only maps the resolved keys onto the domain record. It is standalone —
/// not wired into the formatter — so it can never change formatting output on its own.
/// </summary>
public sealed class CsfConfigResolver
{
    private const string CsfRuleKeyPrefix
        = "csf_rule_";

    private const string ReorderMembersKey
        = "csf_reorder_members";

    private const string ReorderParametersKey
        = "csf_reorder_parameters";

    private readonly ConcurrentDictionary<string, CsfOptions> _cache
        = new(
            StringComparer.Ordinal);

    // Every key some discovered .editorconfig sets, in any section (case ignored).
    private readonly IReadOnlySet<string> _keysSet;

    // Null when no .editorconfig was discovered for the scope; For then returns Default.
    private readonly AnalyzerConfigSet? _set;

    private CsfConfigResolver(
        IReadOnlySet<string> keysSet,
        AnalyzerConfigSet? set)
    {
        _set
            = set;

        _keysSet
            = keysSet;
    }

    /// <summary>
    /// True when some <c>.editorconfig</c> discovered for the scope sets
    /// <paramref name="key"/>, in any section (case ignored, as for every editorconfig
    /// key). A caller that asks about one key for many files can skip resolving them when
    /// no config sets it.
    /// </summary>
    public bool AnyConfigSets(
        string key)
        => _keysSet
            .Contains(
                key);

    /// <summary>
    /// Resolves <paramref name="filePath"/>'s effective <see cref="CsfOptions"/>. Returns
    /// <see cref="CsfOptions.Default"/> when no config governs the scope or resolution fails.
    /// Results are memoized per absolute path; safe to call concurrently.
    /// </summary>
    public CsfOptions For(
        string filePath)
    {
        if (_set is null)
        {
            return CsfOptions.Default;
        }

        return _cache
            .GetOrAdd(
                Path
                    .GetFullPath(
                        filePath),
                Resolve);
    }

    /// <summary>
    /// Builds a resolver for <paramref name="scopePaths"/> by ascending each path's directory
    /// chain and collecting every <c>.editorconfig</c> found, stopping a chain at the first
    /// <c>root = true</c> file. Configs are deduped by absolute path and fed to one
    /// <see cref="AnalyzerConfigSet"/>. Resilient: file IO / parse failures skip that one config
    /// rather than throwing.
    /// </summary>
    public static CsfConfigResolver ForScope(
        IReadOnlyList<string> scopePaths)
    {
        Dictionary<string, AnalyzerConfig> configsByPath
            = new(
                StringComparer.Ordinal);

        HashSet<string> keysSet
            = new(
                StringComparer.OrdinalIgnoreCase);

        // Each directory is looked at once: a chain that reaches a directory an earlier
        // chain walked has nothing left to collect, since the earlier one went on from there
        // to its root config.
        HashSet<string> walkedDirectories
            = new(
                StringComparer.Ordinal);

        foreach (var scopePath in scopePaths)
        {
            CollectChain(
                configsByPath,
                keysSet,
                StartingDirectory(
                    scopePath),
                walkedDirectories);
        }

        return new CsfConfigResolver(
            keysSet,
            configsByPath.Count == 0
                ? null
                : AnalyzerConfigSet
                    .Create(
                        configsByPath.Values));
    }

    // Each directory in the chain, nearest-first, until a root config is collected. Parse /
    // IO failures degrade that one config (skipped) so discovery never throws.
    private static void CollectChain(
        Dictionary<string, AnalyzerConfig> configsByPath,
        HashSet<string> keysSet,
        string? startingDirectory,
        HashSet<string> walkedDirectories)
    {
        for (
            var directory = startingDirectory;
            directory is not null;
            directory
                = Path
                    .GetDirectoryName(
                        directory))
        {
            if (!walkedDirectories
                .Add(
                    directory))
            {
                return;
            }

            var editorConfigPath
                = Path
                    .Combine(
                        directory,
                        ".editorconfig");

            if (StopsChain(configsByPath, editorConfigPath, keysSet))
            {
                return;
            }
        }
    }

    // True (stops the chain) once a root config has been collected. Parse / IO failures skip the
    // config and let the chain continue.
    private static bool StopsChain(
        Dictionary<string, AnalyzerConfig> configsByPath,
        string editorConfigPath,
        HashSet<string> keysSet)
    {
        if (!File
            .Exists(
                editorConfigPath))
        {
            return false;
        }

        var fullPath
            = Path
                .GetFullPath(
                    editorConfigPath);

        if (configsByPath.ContainsKey(fullPath))
        {
            // A shared ancestor already walked from another scope path; its root-ness stopped
            // that walk, so this one stops here too.
            return true;
        }

        try
        {
            var editorConfigText
                = File
                    .ReadAllText(
                        fullPath);

            configsByPath[fullPath]
                = AnalyzerConfig
                    .Parse(
                        editorConfigText,
                        fullPath);

            RecordKeys(
                editorConfigText,
                keysSet);

            return DeclaresRoot(
                editorConfigText);
        }
        catch (Exception exception)
        when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException)
        {
            return false;
        }
    }

    // The first non-blank, non-comment preamble line `root = true` (before any [section]),
    // case-insensitive. AnalyzerConfig.IsRoot is internal to Roslyn, so discovery bounds itself
    // off the file text; resolution still defers wholly to AnalyzerConfigSet, which independently
    // honors root.
    // Every key the config sets, in any section, for AnyConfigSets. Blank, comment and
    // section lines are skipped; a key is what comes before the first '=' or ':' on its
    // line, as in Roslyn's parser.
    private static void RecordKeys(
        string editorConfigText,
        HashSet<string> keysSet)
    {
        foreach (var rawLine in editorConfigText
                .Split(
                    '\n'))
        {
            var line
                = rawLine
                    .Trim();

            if (line.Length == 0
                || line[0] is '#' or ';' or '[')
            {
                continue;
            }

            var separator
                = line
                    .IndexOfAny(
                        [
                            '=',
                            ':',
                        ]);

            if (separator > 0)
            {
                keysSet
                    .Add(
                        line[..separator].Trim());
            }
        }
    }

    private static bool DeclaresRoot(
        string editorConfigText)
    {
        foreach (var rawLine in editorConfigText
                .Split(
                    '\n'))
        {
            var line
                = rawLine
                    .Trim();

            if (line.Length == 0
                || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[')
            {
                return false;
            }

            if (LineDeclaresRoot(out var declaresRoot, line))
            {
                return declaresRoot;
            }
        }

        return false;
    }

    private static bool LineDeclaresRoot(
        out bool declaresRoot,
        string line)
    {
        declaresRoot
            = false;

        var equalsIndex
            = line
                .IndexOf(
                    '=');

        if (equalsIndex < 0)
        {
            return false;
        }

        if (!line[..equalsIndex]
            .Trim()
            .Equals(
                "root",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        declaresRoot
            = line[(equalsIndex + 1)..]
                .Trim()
                .Equals(
                    "true",
                    StringComparison.OrdinalIgnoreCase);

        return true;
    }

    private static string? StartingDirectory(
        string scopePath)
    {
        if (Directory.Exists(scopePath))
        {
            return Path
                .GetFullPath(
                    scopePath);
        }

        return Path
            .GetDirectoryName(
                Path
                    .GetFullPath(
                        scopePath));
    }

    // A csf_rule_<id> override: explicit false disables the rule, explicit true re-enables it
    // (winning over a standard-key disable), a malformed value is ignored.
    private static void ApplyCsfRuleOverride(
        HashSet<string> disabledRuleIds,
        bool? enabled,
        string ruleId)
    {
        if (enabled == false)
        {
            disabledRuleIds
                .Add(
                    ruleId);
        }
        else if (enabled == true)
        {
            disabledRuleIds
                .Remove(
                    ruleId);
        }
    }

    // Disabled rule ids: the standard csharp_*/dotnet_* style keys (via StyleKeyAliases) seed the
    // set, the dotnet_diagnostic.<id>.severity = none/silent suppressions (from Roslyn's
    // TreeOptions) union in, then bespoke csf_rule_<id> keys override it — csf_rule_x = false adds
    // x, csf_rule_x = true removes it (an explicit escape hatch that re-enables a rule any disable
    // form set, including a severity suppression). The resolver does not validate ids against the
    // real rule list (DDD: the pipeline owns rule-id matching, and an unknown id is harmless — the
    // filter simply never matches it).
    private static HashSet<string> DisabledRuleIds(
        ImmutableDictionary<string, string> options,
        IReadOnlySet<string> suppressedDiagnosticIds)
    {
        HashSet<string> disabledRuleIds
            = new(
                StyleKeyAliases
                    .DisabledRulesFrom(
                        options),
                StringComparer.Ordinal);

        // dotnet_diagnostic.<id>.severity = none/silent disables the mapped rule. Roslyn routes
        // these into AnalyzerConfigOptionsResult.TreeOptions (NOT the AnalyzerOptions map above),
        // so the resolver must feed the suppressed ids through StyleKeyAliases separately — this
        // is the wiring that makes the ~10 severity aliases actually fire (FIX 3). Unioned BEFORE
        // the csf_rule_<id> loop so csf_rule_<id> = true still wins (re-enable) over a suppression.
        disabledRuleIds
            .UnionWith(
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        suppressedDiagnosticIds));

        // Rules that ship OFF by default are disabled unless an explicit csf_rule_<id> = true
        // (or a re-enabling severity key) removes them below — the same escape hatch a
        // standard-key disable uses, so default-off and user-disable share one code path.
        disabledRuleIds
            .UnionWith(
                DefaultDisabledRules.Ids);

        foreach (var (key, value) in options)
        {
            if (!key
                .StartsWith(
                    CsfRuleKeyPrefix,
                    StringComparison.Ordinal))
            {
                continue;
            }

            var enabled
                = ParseBool(
                    value);

            ApplyCsfRuleOverride(
                disabledRuleIds,
                enabled,
                key[CsfRuleKeyPrefix.Length..]);
        }

        return disabledRuleIds;
    }

    // Lowercase editorconfig bool: true/false (case-insensitive) -> the bool; null otherwise so
    // callers can tell absent/malformed apart from an explicit value.
    private static bool? ParseBool(
        string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (value.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    private CsfOptions Resolve(
        string fullPath)
    {
        ImmutableDictionary<string, string> options;

        IReadOnlySet<string> suppressedDiagnosticIds;

        try
        {
            // dotnet_diagnostic.<id>.severity keys do NOT land in AnalyzerOptions — Roslyn routes
            // them into the separate TreeOptions map (id -> ReportDiagnostic). Read both from the
            // one result: AnalyzerOptions for the named style keys, TreeOptions (filtered to the
            // suppressing severities) for the diagnostic-id disables (FIX 3).
            var analyzerConfigOptionsResult
                = _set!
                    .GetOptionsForSourcePath(
                        fullPath);

            options
                = analyzerConfigOptionsResult
                    .AnalyzerOptions;

            suppressedDiagnosticIds
                = SuppressedDiagnosticIds(
                    analyzerConfigOptionsResult.TreeOptions);
        }
        catch (Exception exception)
        when (exception is ArgumentException or InvalidOperationException)
        {
            // GetOptionsForSourcePath can throw on a malformed path or corrupt internal state —
            // degrade this file to defaults rather than crashing the format run. Genuinely fatal
            // exceptions (OOM etc.) are intentionally NOT swallowed.
            return CsfOptions.Default;
        }

        return new CsfOptions(
            DisabledRuleIds: DisabledRuleIds(
                options,
                suppressedDiagnosticIds),
            RawKeys: options,
            ReorderMembers: ResolvedBool(
                fallback: true,
                key: ReorderMembersKey,
                options: options),
            ReorderParameters: ResolvedBool(
                fallback: true,
                key: ReorderParametersKey,
                options: options),
            SeparateImportDirectiveGroups: ResolvedBool(
                fallback: false,
                key: "dotnet_separate_import_directive_groups",
                options: options),
            SortSystemDirectivesFirst: ResolvedBool(
                fallback: true,
                key: "dotnet_sort_system_directives_first",
                options: options),
            Whitespace: Whitespace(
                options));
    }

    // The diagnostic ids in TreeOptions whose effective severity suppresses the rule:
    // ReportDiagnostic.Suppress (from `severity = none`) or .Hidden (from `severity = silent`) —
    // both mean "not enforced", matching the none/silent convention the named-key path uses. A
    // Warn / Info / Error / Default entry is enforced, so it is NOT collected. Roslyn keys
    // TreeOptions by the (lowercased) bare diagnostic id, which is the form StyleKeyAliases maps.
    private static HashSet<string> SuppressedDiagnosticIds(
        ImmutableDictionary<string, ReportDiagnostic> treeOptions)
    {
        HashSet<string> suppressedDiagnosticIds
            = new(
                StringComparer.Ordinal);

        foreach (var (diagnosticId, reportDiagnostic) in treeOptions)
        {
            if (SeveritySuppresses(reportDiagnostic))
            {
                suppressedDiagnosticIds
                    .Add(
                        diagnosticId);
            }
        }

        return suppressedDiagnosticIds;
    }

    // `severity = none` -> Suppress, `severity = silent` -> Hidden; both turn the rule off. Every
    // other ReportDiagnostic (Warn/Info/Error/Default) leaves it enforced.
    private static bool SeveritySuppresses(
        ReportDiagnostic reportDiagnostic)
        => reportDiagnostic is ReportDiagnostic.Suppress
            or ReportDiagnostic.Hidden;

    private static bool ResolvedBool(
        bool fallback,
        string key,
        ImmutableDictionary<string, string> options)
        => options
            .TryGetValue(
                key,
                out var value)
            ? ParseBool(value) ?? fallback
            : fallback;

    private static WhitespaceOptions Whitespace(
        ImmutableDictionary<string, string> options)
        => WhitespaceOptions.Default with
        {
            IndentSize = ResolvedIndentSize(options),
            IndentStyle = ResolvedIndentStyle(options),
            InsertFinalNewline = ResolvedBool(WhitespaceOptions.Default.InsertFinalNewline, "insert_final_newline", options),
            LineEnding = ResolvedLineEnding(options),
            TrimTrailingWhitespace = ResolvedBool(WhitespaceOptions.Default.TrimTrailingWhitespace, "trim_trailing_whitespace", options),
            Utf8Bom = ResolvedUtf8Bom(options),
        };

    private static int ResolvedIndentSize(
        ImmutableDictionary<string, string> options)
        => options
            .TryGetValue(
                "indent_size",
                out var value)
            && int
                .TryParse(
                    value,
                    out var indentSize)
            && indentSize > 0
            ? indentSize
            : WhitespaceOptions
                .Default
                .IndentSize;

    private static IndentStyle ResolvedIndentStyle(
        ImmutableDictionary<string, string> options)
    {
        if (!options
            .TryGetValue(
                "indent_style",
                out var value))
        {
            return WhitespaceOptions
                .Default
                .IndentStyle;
        }

        if (value.Equals("space", StringComparison.OrdinalIgnoreCase))
        {
            return IndentStyle.Space;
        }

        if (value.Equals("tab", StringComparison.OrdinalIgnoreCase))
        {
            return IndentStyle.Tab;
        }

        return WhitespaceOptions
            .Default
            .IndentStyle;
    }

    private static LineEnding ResolvedLineEnding(
        ImmutableDictionary<string, string> options)
    {
        if (!options
            .TryGetValue(
                "end_of_line",
                out var value))
        {
            return WhitespaceOptions
                .Default
                .LineEnding;
        }

        if (value.Equals("lf", StringComparison.OrdinalIgnoreCase))
        {
            return LineEnding.Lf;
        }

        if (value.Equals("crlf", StringComparison.OrdinalIgnoreCase))
        {
            return LineEnding.Crlf;
        }

        // `cr` and anything malformed keep csf's default.
        return WhitespaceOptions
            .Default
            .LineEnding;
    }

    private static bool ResolvedUtf8Bom(
        ImmutableDictionary<string, string> options)
        => options
            .TryGetValue(
                "charset",
                out var value)
            && value
                .Equals(
                    "utf-8-bom",
                    StringComparison.OrdinalIgnoreCase);
}
