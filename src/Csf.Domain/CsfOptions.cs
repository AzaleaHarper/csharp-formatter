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

    /// <summary>Whether <paramref name="ruleId"/> (a snake_case rewriter id) is enabled.</summary>
    public bool RuleEnabled(
        string ruleId)
        => !DisabledRuleIds
            .Contains(
                ruleId);
}
