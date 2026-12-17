namespace Csf.Domain;

/// <summary>
/// Translates the ecosystem-standard <c>csharp_*</c>/<c>dotnet_*</c> <c>.editorconfig</c> STYLE
/// keys csf supports into the csf rule ids they disable. Pure — a function over an
/// already-resolved key/value map (no I/O, no Roslyn). Absent, unknown, or malformed keys are
/// neutral. The caller (<c>Csf.Workspace.CsfConfigResolver</c>) unions the result into the
/// disabled-rule set, then applies the bespoke <c>csf_rule_&lt;id&gt;</c> overrides on top.
/// </summary>
/// <remarks>
/// Three standard forms turn a rule off: boolean style keys (<c>Aliases</c>), enum-valued style
/// keys (<c>EnumAliases</c>, plus <c>csharp_preferred_modifier_order</c>), and
/// <c>dotnet_diagnostic.&lt;id&gt;.severity = none/silent</c>, the only form that reaches
/// <c>redundant_cast</c>, <c>unused_private_member</c> and <c>unused_using</c>.
/// </remarks>
public static class StyleKeyAliases
{
    private static readonly Alias[] Aliases
        =
        [
            new(
                Keys: [
                    "dotnet_style_prefer_compound_assignment",
                ],
                RuleId: "compound_assignment",
                TransformValue: true),
            new(
                Keys: [
                    "csharp_style_prefer_pattern_matching",
                ],
                RuleId: "null_check_to_pattern",
                TransformValue: true),
            new(
                Keys: [
                    "csharp_style_prefer_switch_expression",
                ],
                RuleId: "switch_to_expression",
                TransformValue: true),
            new(
                Keys: [
                    "csharp_prefer_simple_default_expression",
                ],
                RuleId: "target_typed_default",
                TransformValue: true),
            new(
                Keys: [
                    "csharp_style_implicit_object_creation_when_type_is_apparent",
                ],
                RuleId: "target_typed_new",
                TransformValue: true),
            new(
                Keys: [
                    "dotnet_style_qualification_for_event",
                    "dotnet_style_qualification_for_field",
                    "dotnet_style_qualification_for_method",
                    "dotnet_style_qualification_for_property",
                ],
                RuleId: "this_qualifier_strip",
                TransformValue: false),
            new(
                Keys: [
                    "csharp_style_var_elsewhere",
                    "csharp_style_var_for_built_in_types",
                    "csharp_style_var_when_type_is_apparent",
                ],
                RuleId: "var_vs_explicit",
                TransformValue: true),
        ];

    // csf's canonical modifier order (mirrors ModifierOrderRewriter.BuildRank). A configured
    // csharp_preferred_modifier_order this order breaks (or severity none/silent) disables
    // modifier_order; see ModifierOrderKeyDisablesRule.
    internal static readonly string CsfDefaultModifierOrder
        = """public, internal, protected, private, virtual, extern, override, abstract, new, static, async, sealed, unsafe, volatile, readonly, file, required""";

    // dotnet_diagnostic.<id>.severity = none/silent disables the mapped rule. Roslyn lowercases
    // editorconfig keys, so these are the lowercased resolved keys. compound_assignment has two:
    // ide0054 (`x = x + 1`) and ide0074 (the `??=` form).
    private static readonly (string RuleId, string SeverityKey)[]
        DiagnosticSeverityAliases
            =
            [
                (
                    "compound_assignment",
                    "dotnet_diagnostic.ide0054.severity"),
                (
                    "compound_assignment",
                    "dotnet_diagnostic.ide0074.severity"),
                (
                    "redundant_cast",
                    "dotnet_diagnostic.ide0004.severity"),
                (
                    "switch_to_expression",
                    "dotnet_diagnostic.ide0066.severity"),
                (
                    "target_typed_default",
                    "dotnet_diagnostic.ide0034.severity"),
                (
                    "target_typed_new",
                    "dotnet_diagnostic.ide0090.severity"),
                (
                    "this_qualifier_strip",
                    "dotnet_diagnostic.ide0003.severity"),
                (
                    "unused_private_member",
                    "dotnet_diagnostic.ide0051.severity"),
                (
                    "unused_using",
                    "dotnet_diagnostic.ide0005.severity"),
                (
                    "var_vs_explicit",
                    "dotnet_diagnostic.ide0007.severity"),
            ];

    // always_for_clarity means the user wants parens KEPT, incompatible with csf's strip rule;
    // never_if_unnecessary is csf's own behaviour. Two rows share the accessibility key because
    // an EnumAlias holds one DisableValue: never and omit_if_default both mean "do not add missing
    // modifiers", which contradicts explicit_access; always and for_non_interface_members match it.
    // Unlike a boolean key, a none/silent severity here is neutral.
    private static readonly EnumAlias[] EnumAliases
        =
        [
            new(
                DisableValue: "always_for_clarity",
                Keys: [
                    "dotnet_style_parentheses_in_arithmetic_binary_operators",
                    "dotnet_style_parentheses_in_other_binary_operators",
                    "dotnet_style_parentheses_in_other_operators",
                    "dotnet_style_parentheses_in_relational_binary_operators",
                ],
                RuleId: "strip_redundant_parens"),
            new(
                DisableValue: "never",
                Keys: [
                    "dotnet_style_require_accessibility_modifiers",
                ],
                RuleId: "explicit_access"),
            new(
                DisableValue: "omit_if_default",
                Keys: [
                    "dotnet_style_require_accessibility_modifiers",
                ],
                RuleId: "explicit_access"),
        ];

    // Derived from DiagnosticSeverityAliases so the severity-key form and the bare ids Roslyn
    // surfaces in TreeOptions cannot drift apart.
    private static readonly Dictionary<string, string> RuleIdByDiagnosticId
        = BuildRuleIdByDiagnosticId();

    /// <summary>
    /// The csf rule ids disabled by the standard style keys present in
    /// <paramref name="resolvedKeys"/> (the resolved key/value map for one file).
    /// </summary>
    public static IReadOnlySet<string> DisabledRulesFrom(
        IReadOnlyDictionary<string, string> resolvedKeys)
    {
        HashSet<string> disabledRuleIds
            = new(
                StringComparer.Ordinal);

        foreach (var alias in Aliases)
        {
            if (AliasDisablesRule(
                alias,
                resolvedKeys))
            {
                disabledRuleIds
                    .Add(
                        alias.RuleId);
            }
        }

        foreach (var enumAlias in EnumAliases)
        {
            if (EnumAliasDisablesRule(
                enumAlias,
                resolvedKeys))
            {
                disabledRuleIds
                    .Add(
                        enumAlias.RuleId);
            }
        }

        if (ModifierOrderKeyDisablesRule(
            resolvedKeys))
        {
            disabledRuleIds
                .Add(
                    "modifier_order");
        }

        foreach (var (ruleId, severityKey) in DiagnosticSeverityAliases)
        {
            if (DiagnosticSeverityDisablesRule(
                resolvedKeys,
                severityKey))
            {
                disabledRuleIds
                    .Add(
                        ruleId);
            }
        }

        return disabledRuleIds;
    }

    /// <summary>
    /// The csf rule ids disabled by the SUPPRESSED diagnostic ids in
    /// <paramref name="suppressedDiagnosticIds"/> — the bare ids (e.g. <c>ide0051</c>) the caller
    /// pulled from Roslyn's <c>AnalyzerConfigOptionsResult.TreeOptions</c> and already filtered to
    /// the suppressing severities, mapped through the same aliases as the severity keys.
    /// </summary>
    /// <remarks>
    /// This is where <c>dotnet_diagnostic.&lt;id&gt;.severity = none|silent</c> disables a rule in
    /// a real run: Roslyn's <c>AnalyzerConfigSet</c> routes those keys into <c>TreeOptions</c> (a
    /// diagnostic-id → <c>ReportDiagnostic</c> map: <c>none</c> → <c>Suppress</c>, <c>silent</c> →
    /// <c>Hidden</c>), not the <c>AnalyzerOptions</c> string map <see cref="DisabledRulesFrom"/>
    /// reads. The <c>ReportDiagnostic</c> filtering lives in the caller
    /// (<c>Csf.Workspace.CsfConfigResolver</c>) to keep <c>Csf.Domain</c> free of any
    /// <c>Microsoft.CodeAnalysis</c> reference. The caller applies <c>csf_rule_&lt;id&gt; = true</c>
    /// after unioning this set, so an explicit re-enable still wins over a severity suppression.
    /// </remarks>
    public static IReadOnlySet<string> DisabledRulesFromSuppressedDiagnostics(
        IReadOnlySet<string> suppressedDiagnosticIds)
    {
        HashSet<string> disabledRuleIds
            = new(
                StringComparer.Ordinal);

        foreach (var suppressedDiagnosticId in suppressedDiagnosticIds)
        {
            AddRuleForSuppressedDiagnostic(
                disabledRuleIds,
                suppressedDiagnosticId);
        }

        return disabledRuleIds;
    }

    // An unmapped id (an analyzer csf does not auto-apply) is neutral. The id is lowercased so an
    // upper-case TreeOptions key still resolves, though Roslyn lowercases them.
    private static void AddRuleForSuppressedDiagnostic(
        HashSet<string> disabledRuleIds,
        string suppressedDiagnosticId)
    {
        if (RuleIdByDiagnosticId
            .TryGetValue(
                suppressedDiagnosticId.ToLowerInvariant(),
                out var ruleId))
        {
            disabledRuleIds
                .Add(
                    ruleId);
        }
    }

    // A rule with two diagnostic aliases (compound_assignment) yields two entries.
    private static Dictionary<string, string> BuildRuleIdByDiagnosticId()
    {
        Dictionary<string, string> ruleIdByDiagnosticId
            = new(
                StringComparer.Ordinal);

        foreach (var (ruleId, severityKey) in DiagnosticSeverityAliases)
        {
            ruleIdByDiagnosticId[
                DiagnosticIdFromSeverityKey(
                    severityKey)]
                = ruleId;
        }

        return ruleIdByDiagnosticId;
    }

    // The bare diagnostic id inside a `dotnet_diagnostic.<id>.severity` key (e.g. `ide0051`).
    private static string DiagnosticIdFromSeverityKey(
        string severityKey)
        => severityKey[
            "dotnet_diagnostic.".Length..^".severity".Length];

    private static bool AliasDisablesRule(
        Alias alias,
        IReadOnlyDictionary<string, string> resolvedKeys)
        => alias
            .Keys
            .Any(
                key => KeyTurnsRuleOff(
                    key,
                    resolvedKeys,
                    alias.TransformValue));

    // A present key turns its rule off when severity is none/silent OR its boolean value differs
    // from the rule's transform value. Absent or malformed-bool keys are neutral (return false).
    private static bool KeyTurnsRuleOff(
        string key,
        IReadOnlyDictionary<string, string> resolvedKeys,
        bool transformValue)
    {
        if (!resolvedKeys
            .TryGetValue(
                key,
                out var rawValue))
        {
            return false;
        }

        var (
            value,
            severity)
            = SplitValueAndSeverity(
                rawValue);

        if (SeverityDisables(
            severity))
        {
            return true;
        }

        var parsedBool
            = ParseBool(
                value);

        if (parsedBool is null)
        {
            return false;
        }

        return parsedBool != transformValue;
    }

    // An editorconfig style value is `value[:severity]`. Split on the first colon; trim both halves.
    private static (string Value, string? Severity) SplitValueAndSeverity(
        string rawValue)
    {
        var colonIndex
            = rawValue
                .IndexOf(
                    ':');

        if (colonIndex < 0)
        {
            return (
                rawValue.Trim(),
                null);
        }

        return (
            rawValue[..colonIndex].Trim(),
            rawValue[
                (colonIndex + 1)..]
                .Trim());
    }

    // none/silent ⇒ the rule is not enforced, so csf must not auto-apply it (user's design choice).
    private static bool SeverityDisables(
        string? severity)
    {
        if (severity is null)
        {
            return false;
        }

        return severity
            .Equals(
                "none",
                StringComparison.OrdinalIgnoreCase)
            || severity
                .Equals(
                    "silent",
                    StringComparison.OrdinalIgnoreCase);
    }

    // Case-insensitive editorconfig bool; null for absent/malformed so the caller treats it as
    // neutral. (Mirrors CsfConfigResolver's own ParseBool, which lives in a different assembly —
    // Csf.Domain must not depend on Csf.Workspace, so the small duplication is intentional.)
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

    // An enum-valued key disables its rule when ANY key's value equals the disable-value AND severity
    // is not none/silent (a suppressed key is neutral, consistent with boolean alias convention).
    private static bool EnumAliasDisablesRule(
        EnumAlias enumAlias,
        IReadOnlyDictionary<string, string> resolvedKeys)
        => enumAlias
            .Keys
            .Any(
                key => EnumKeyTurnsRuleOff(
                    enumAlias.DisableValue,
                    key,
                    resolvedKeys));

    private static bool EnumKeyTurnsRuleOff(
        string disableValue,
        string key,
        IReadOnlyDictionary<string, string> resolvedKeys)
    {
        if (!resolvedKeys
            .TryGetValue(
                key,
                out var rawValue))
        {
            return false;
        }

        var (
            value,
            severity)
            = SplitValueAndSeverity(
                rawValue);

        if (SeverityDisables(
            severity))
        {
            return false;
        }

        return value
            .Equals(
                disableValue,
                StringComparison.OrdinalIgnoreCase);
    }

    // csharp_preferred_modifier_order = <comma-list>[:severity] → modifier_order.
    // Disabled when: severity is none/silent, OR csf's own order breaks the configured one.
    // The configured list ranks the modifiers it names; one it leaves out ranks after every
    // listed one (as Roslyn's IDE0036 reads it: `readonly static` is flagged under a list that
    // names `static` but not `readonly`). So a list csf's order already satisfies keeps the
    // rule on (csf's first twelve modifiers, say, a list real repositories use) and only a
    // conflicting order turns it off. Absent key is neutral. Following a conflicting
    // order instead of csf's own is out of scope.
    private static bool ModifierOrderKeyDisablesRule(
        IReadOnlyDictionary<string, string> resolvedKeys)
    {
        if (!resolvedKeys
            .TryGetValue(
                "csharp_preferred_modifier_order",
                out var rawValue))
        {
            return false;
        }

        var (
            value,
            severity)
            = SplitValueAndSeverity(
                rawValue);

        if (SeverityDisables(
            severity))
        {
            return true;
        }

        return !CsfOrderSatisfies(
            value);
    }

    // True when csf's own order, ranked by the configured list, never steps back: each csf
    // modifier ranks at or after the one before it. Duplicates keep their first rank; empty
    // tokens are ignored, so an empty list names nothing and leaves csf's order satisfied.
    private static bool CsfOrderSatisfies(
        string configuredOrder)
    {
        Dictionary<string, int> rankByModifier
            = new(
                StringComparer.Ordinal);

        foreach (var modifier in ModifierTokens(
            configuredOrder))
        {
            rankByModifier
                .TryAdd(
                    modifier,
                    rankByModifier.Count);
        }

        var previousRank
            = -1;

        foreach (var modifier in ModifierTokens(
            CsfDefaultModifierOrder))
        {
            var rank
                = rankByModifier
                    .TryGetValue(
                        modifier,
                        out var listedRank)
                ? listedRank
                : int.MaxValue;

            if (rank < previousRank)
            {
                return false;
            }

            previousRank
                = rank;
        }

        return true;
    }

    // A comma-separated modifier order string as its tokens: each trimmed + lowercased,
    // empty ones dropped.
    private static IEnumerable<string> ModifierTokens(
        string value)
        => value
            .Split(
                ',')
            .Select(
                token => token
                    .Trim()
                    .ToLowerInvariant())
            .Where(
                token => token.Length > 0);

    // dotnet_diagnostic.<id>.severity carries a bare severity (no `value:` prefix); the rule is
    // disabled when that severity is none/silent.
    private static bool DiagnosticSeverityDisablesRule(
        IReadOnlyDictionary<string, string> resolvedKeys,
        string severityKey)
    {
        if (!resolvedKeys
            .TryGetValue(
                severityKey,
                out var severity))
        {
            return false;
        }

        return SeverityDisables(
            severity.Trim());
    }

    // One csf rule and the standard keys that feed it. TransformValue is the boolean value at
    // which csf SHOULD perform the rule's transform (its polarity): var/default/new/switch/compound
    // transform at `true`; this-qualifier stripping transforms at `false` (csf strips `this.`, which
    // is the "no qualifier" preference). A present key turns the rule OFF when its severity is
    // none/silent OR its value is not TransformValue; since each rule is all-or-nothing, ANY
    // contributing key turning it off disables it.
    private sealed record Alias(
        string[] Keys,
        string RuleId,
        bool TransformValue);

    // One csf rule and the enum-valued keys that feed it. DisableValue is the string value that,
    // when present on ANY key (with severity not none/silent), disables the rule. Used for keys like
    // dotnet_style_parentheses_in_* whose values are named strings rather than booleans.
    private sealed record EnumAlias(
        string[] Keys,
        string RuleId,
        string DisableValue);
}
