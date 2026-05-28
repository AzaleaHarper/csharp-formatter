using System;
using System.Collections.Generic;
using System.Linq;

namespace Csf.Domain;

/// <summary>
/// Translates the ecosystem-standard <c>csharp_*</c>/<c>dotnet_*</c> <c>.editorconfig</c> STYLE
/// keys csf supports into the csf rule ids they disable. Pure — a function over an
/// already-resolved key/value map (no I/O, no Roslyn). Absent, unknown, or malformed keys are
/// neutral. The caller (<c>Csf.Workspace.CsfConfigResolver</c>) unions the result into the
/// disabled-rule set, then applies the bespoke <c>csf_rule_&lt;id&gt;</c> overrides on top.
/// </summary>
/// <remarks>
/// Supported keys (Batch 1): <c>csharp_style_var_for_built_in_types</c> /
/// <c>csharp_style_var_when_type_is_apparent</c> / <c>csharp_style_var_elsewhere</c>
/// (→ <c>var_vs_explicit</c>); <c>dotnet_style_qualification_for_field</c> / <c>_property</c> /
/// <c>_method</c> / <c>_event</c> (→ <c>this_qualifier_strip</c>);
/// <c>csharp_prefer_simple_default_expression</c> (→ <c>target_typed_default</c>);
/// <c>csharp_style_implicit_object_creation_when_type_is_apparent</c> (→ <c>target_typed_new</c>);
/// <c>csharp_style_prefer_switch_expression</c> (→ <c>switch_to_expression</c>);
/// <c>dotnet_style_prefer_compound_assignment</c> (→ <c>compound_assignment</c>).
/// Batch 3 adds <c>dotnet_diagnostic.&lt;IDE-id&gt;.severity = none/silent</c> — the third standard
/// disable form (after <c>csf_rule_*</c> and the named style keys); covers all eight mapped rules
/// and uniquely reaches <c>redundant_cast</c> and <c>unused_using</c> (no boolean style key exists
/// for those two).
/// </remarks>
public static class StyleKeyAliases
{
    private static readonly Alias[] Aliases =
    [
        new(
            Keys: [
                "dotnet_style_prefer_compound_assignment"
            ],
            RuleId: "compound_assignment",
            TransformValue: true),
        new(
            Keys: [
                "csharp_style_prefer_switch_expression"
            ],
            RuleId: "switch_to_expression",
            TransformValue: true),
        new(
            Keys: [
                "csharp_prefer_simple_default_expression"
            ],
            RuleId: "target_typed_default",
            TransformValue: true),
        new(
            Keys: [
                "csharp_style_implicit_object_creation_when_type_is_apparent"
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

    // dotnet_diagnostic.<id>.severity = none/silent disables the mapped rule — the third standard
    // way to turn a rule off (after csf_rule_ and the named style keys above). Roslyn lowercases
    // editorconfig keys, so these are the lowercased resolved keys. ide0004/ide0005 are NEW coverage
    // (no boolean style key reaches redundant_cast / unused_using).
    private static readonly (string RuleId, string SeverityKey)[] DiagnosticSeverityAliases =
    [
        (
            "compound_assignment",
            "dotnet_diagnostic.ide0054.severity"),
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
            "unused_using",
            "dotnet_diagnostic.ide0005.severity"),
        (
            "var_vs_explicit",
            "dotnet_diagnostic.ide0007.severity"),
    ];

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
            if (AliasDisablesRule(alias, resolvedKeys))
            {
                disabledRuleIds
                    .Add(
                        alias
                            .RuleId);
            }
        }

        foreach (var(ruleId, severityKey) in DiagnosticSeverityAliases)
        {
            if (DiagnosticSeverityDisablesRule(resolvedKeys, severityKey))
            {
                disabledRuleIds
                    .Add(
                        ruleId);
            }
        }

        return disabledRuleIds;
    }

    private static bool AliasDisablesRule(
        Alias alias,
        IReadOnlyDictionary<string, string> resolvedKeys)
        => alias
            .Keys
            .Any(key => KeyTurnsRuleOff(key, resolvedKeys, alias.TransformValue));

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

        if (SeverityDisables(severity))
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
                rawValue
                    .Trim(),
                null);
        }

        return (
            rawValue[..colonIndex]
                .Trim(),
            rawValue[(colonIndex + 1)..]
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

        return severity.Equals("none", StringComparison.OrdinalIgnoreCase) || severity.Equals("silent", StringComparison.OrdinalIgnoreCase);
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
            severity
                .Trim());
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
}
