using System.Collections.Concurrent;
using System.Collections.Immutable;
using Csf.Domain;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Resolves a source file's <see cref="CsfOptions"/> from the <c>.editorconfig</c> files
/// above a scope. Section matching and nearest-wins inheritance are Roslyn's
/// (<see cref="AnalyzerConfigSet"/>); this type maps the resolved keys onto the record.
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

    private readonly IReadOnlySet<string> _keysSet;

    // Null when the scope has no .editorconfig.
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
    /// Whether some <c>.editorconfig</c> of the scope sets <paramref name="key"/> in any
    /// section, so a caller asking about one key for many files can skip resolving them.
    /// </summary>
    public bool AnyConfigSets(
        string key)
        => _keysSet
            .Contains(
                key);

    /// <summary>
    /// The options in force for <paramref name="filePath"/>; <see cref="CsfOptions.Default"/>
    /// when no config governs the scope or resolution fails.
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

    private CsfOptions Resolve(
        string fullPath)
    {
        ImmutableDictionary<string, string> options;

        IReadOnlySet<string> suppressedDiagnosticIds;

        try
        {
            // Roslyn routes dotnet_diagnostic.<id>.severity keys into TreeOptions, not
            // AnalyzerOptions.
            var analyzerConfigOptionsResult
                = _set!
                    .GetOptionsForSourcePath(
                        fullPath);

            options
                = analyzerConfigOptionsResult
                    .AnalyzerOptions;

            suppressedDiagnosticIds
                = SuppressedDiagnosticIds(
                    analyzerConfigOptionsResult
                        .TreeOptions);
        }
        catch (Exception exception)
        when (exception is ArgumentException
            or InvalidOperationException)
        {
            // A malformed path degrades this file to the defaults rather than ending the run.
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

    private static HashSet<string> SuppressedDiagnosticIds(
        ImmutableDictionary<string, ReportDiagnostic> treeOptions)
    {
        HashSet<string> suppressedDiagnosticIds
            = new(
                StringComparer.Ordinal);

        foreach (var (diagnosticId, reportDiagnostic) in treeOptions)
        {
            if (SeveritySuppresses(
                reportDiagnostic))
            {
                suppressedDiagnosticIds
                    .Add(
                        diagnosticId);
            }
        }

        return suppressedDiagnosticIds;
    }

    // `severity = none` -> Suppress, `severity = silent` -> Hidden; both turn the rule off, as
    // none/silent do for the named style keys.
    private static bool SeveritySuppresses(
        ReportDiagnostic reportDiagnostic)
        => reportDiagnostic is ReportDiagnostic.Suppress
            or ReportDiagnostic.Hidden;

    // The standard style keys and the severity suppressions disable; csf_rule_<id> then
    // overrides either way, so an explicit `csf_rule_x = true` re-enables a rule whatever
    // disabled it. Ids are not validated here: the pipeline owns rule-id matching, and an
    // unknown id matches nothing.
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

        disabledRuleIds
            .UnionWith(
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        suppressedDiagnosticIds));

        // Default-off rules take the same path as user disables, so one override re-enables
        // both.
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

    // A malformed value is ignored.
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

    private static WhitespaceOptions Whitespace(
        ImmutableDictionary<string, string> options)
        => WhitespaceOptions.Default with
        {
            IndentSize
                = ResolvedIndentSize(
                    options),
            IndentStyle
                = ResolvedIndentStyle(
                    options),
            InsertFinalNewline
                = ResolvedBool(
                    WhitespaceOptions
                        .Default
                        .InsertFinalNewline,
                    "insert_final_newline",
                    options),
            LineEnding
                = ResolvedLineEnding(
                    options),
            TrimTrailingWhitespace
                = ResolvedBool(
                    WhitespaceOptions
                        .Default
                        .TrimTrailingWhitespace,
                    "trim_trailing_whitespace",
                    options),
            Utf8Bom
                = ResolvedUtf8Bom(
                    options),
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

        if (value
            .Equals(
                "space",
                StringComparison.OrdinalIgnoreCase))
        {
            return IndentStyle.Space;
        }

        if (value
            .Equals(
                "tab",
                StringComparison.OrdinalIgnoreCase))
        {
            return IndentStyle.Tab;
        }

        return WhitespaceOptions
            .Default
            .IndentStyle;
    }

    private static bool ResolvedBool(
        bool fallback,
        string key,
        ImmutableDictionary<string, string> options)
        => options
            .TryGetValue(
                key,
                out var value)
            ? ParseBool(
                value)
                ?? fallback
            : fallback;

    // Null for a malformed value, so callers can tell it from an explicit one.
    private static bool? ParseBool(
        string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value
            .Equals(
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (value
            .Equals(
                "false",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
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

        if (value
            .Equals(
                "lf",
                StringComparison.OrdinalIgnoreCase))
        {
            return LineEnding.Lf;
        }

        if (value
            .Equals(
                "crlf",
                StringComparison.OrdinalIgnoreCase))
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

    /// <summary>
    /// A resolver over every <c>.editorconfig</c> above <paramref name="scopePaths"/>, each
    /// chain stopping at the first <c>root = true</c>. A config that cannot be read or parsed
    /// is skipped rather than failing the run.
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
                        configsByPath
                            .Values));
    }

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

            if (StopsChain(
                configsByPath,
                editorConfigPath,
                keysSet))
            {
                return;
            }
        }
    }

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

        if (configsByPath
            .ContainsKey(
                fullPath))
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

    // A key is what comes before the first '=' or ':' on its line, as in Roslyn's parser.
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
                || line[0] is '#'
                    or ';'
                    or '[')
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
                        line[..separator]
                            .Trim());
            }
        }
    }

    // Read off the text because AnalyzerConfig.IsRoot is internal to Roslyn; resolution itself
    // still defers to AnalyzerConfigSet, which honours root on its own.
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
                || line[0] is '#'
                    or ';')
            {
                continue;
            }

            if (line[0] == '[')
            {
                return false;
            }

            if (LineDeclaresRoot(
                out var declaresRoot,
                line))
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
        if (Directory
            .Exists(
                scopePath))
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
}
