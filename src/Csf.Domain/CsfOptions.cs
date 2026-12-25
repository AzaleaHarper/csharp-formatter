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

/// <summary>
/// Which signatures the parameter reorder may sort (<c>csf_reorder_parameters</c>), the one
/// that holds back most first: of the values a run's files resolve to, the smallest decides
/// for the run.
/// </summary>
public enum ParameterReorderMode
{
    /// <summary><c>false</c>: no signature is reordered.</summary>
    Off,
    /// <summary>
    /// <c>internal</c>: a signature that code outside the repository can call keeps its order;
    /// every other one is reordered as under <see cref="All"/>.
    /// </summary>
    Internal,
    /// <summary><c>true</c>, the default: every signature whose callers csf can all rewrite.</summary>
    All,
}

/// <summary>Resolved whitespace settings for one file; <see cref="Default"/> is csf's own style.</summary>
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
/// own style, so an absent key changes nothing.
/// </summary>
public sealed record CsfOptions(
    IReadOnlySet<string> DisabledRuleIds,
    bool ReorderMembers,
    ParameterReorderMode ReorderParameters,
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
            RawKeys: new Dictionary<string, string>(StringComparer.Ordinal),
            ReorderMembers: true,
            ReorderParameters: ParameterReorderMode.All,
            SeparateImportDirectiveGroups: false,
            SortSystemDirectivesFirst: true,
            Whitespace: WhitespaceOptions.Default);

    /// <summary>Whether <paramref name="ruleId"/> (a snake_case rewriter id) is enabled.</summary>
    public bool RuleEnabled(
        string ruleId)
        => !DisabledRuleIds.Contains(ruleId);
}
