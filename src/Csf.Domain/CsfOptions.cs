namespace Csf.Domain;

public enum IndentStyle
{
    Space,
    Tab,
}

public enum LineEnding
{
    Crlf,
    Lf,
}

/// <summary>Resolved whitespace settings for one file; <see cref="Default"/> reproduces csf's current output.</summary>
public sealed record WhitespaceOptions(
    int IndentSize,
    IndentStyle IndentStyle,
    bool InsertFinalNewline,
    LineEnding LineEnding,
    bool TrimTrailingWhitespace,
    bool Utf8Bom)
{
    public static WhitespaceOptions Default { get; }
        = new(
            IndentSize: 4,
            IndentStyle: IndentStyle.Space,
            InsertFinalNewline: true,
            LineEnding: LineEnding.Lf,
            TrimTrailingWhitespace: true,
            Utf8Bom: false);
}

/// <summary>
/// csf's resolved configuration for one file, from .editorconfig. Every field defaults to csf's
/// current opinionated behavior, so an absent key is a no-op (byte-identical output).
/// </summary>
public sealed record CsfOptions(
    IReadOnlySet<string> DisabledRuleIds,
    bool ReorderMembers,
    bool ReorderParameters,
    IReadOnlyDictionary<string, string> RawKeys,
    bool SeparateImportDirectiveGroups,
    bool SortSystemDirectivesFirst,
    WhitespaceOptions Whitespace)
{
    public static CsfOptions Default { get; }
        = new(
            DisabledRuleIds: new HashSet<string>(
                DefaultDisabledRules.Ids,
                StringComparer.Ordinal),
            RawKeys: new Dictionary<string, string>(
                StringComparer.Ordinal),
            ReorderMembers: true,
            ReorderParameters: true,
            SeparateImportDirectiveGroups: false,
            SortSystemDirectivesFirst: true,
            Whitespace: WhitespaceOptions.Default);

    /// <summary>
    /// A deterministic string of every config dimension that changes formatted output,
    /// for the incremental format-cache key (so a <c>.editorconfig</c> edit invalidates
    /// stale cached output). <paramref name="memberReorderEnabled"/> is the RUN-level
    /// member-reorder flag, which is not on this per-file record but still shapes output.
    /// Distinct configs yield distinct strings; identical configs yield identical strings.
    /// Every whitespace field is included — even the ones csf does not yet honor — so the
    /// key is future-proof when they start to matter (harmless until then).
    /// <para>
    /// <c>ReorderParameters</c> is intentionally absent: parameter reorder runs only in the
    /// whole-set pre-pass, whose rewritten text becomes this file's hashed input, so its
    /// effect is already captured by the input segment of the key — unlike member reorder,
    /// which ALSO runs per-file inside the format pipeline and so must be folded in here.
    /// </para>
    /// </summary>
    public string ConfigFingerprint(
        bool memberReorderEnabled)
    {
        string[] dimensions =
        [
            ..DisabledRuleIds
                .OrderBy(
                    ruleId => ruleId,
                    StringComparer.Ordinal),
            $"mr={memberReorderEnabled}",
            $"sepgroups={SeparateImportDirectiveGroups}",
            $"sysfirst={SortSystemDirectivesFirst}",
            $"is={Whitespace
                .IndentSize}",
            $"st={Whitespace
                .IndentStyle}",
            $"eol={Whitespace
                .LineEnding}",
            $"fn={Whitespace
                .InsertFinalNewline}",
            $"tt={Whitespace
                .TrimTrailingWhitespace}",
            $"bom={Whitespace
                .Utf8Bom}"
        ];

        return string
            .Join(
                "|",
                dimensions);
    }

    /// <summary>Whether <paramref name="ruleId"/> (a snake_case rewriter id) is enabled.</summary>
    public bool RuleEnabled(
        string ruleId)
        => !DisabledRuleIds
            .Contains(
                ruleId);
}
