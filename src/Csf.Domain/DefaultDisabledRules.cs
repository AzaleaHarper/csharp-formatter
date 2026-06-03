using System;
using System.Collections.Generic;

namespace Csf.Domain;

/// <summary>
/// The csf rule ids that ship OFF by default — disabled unless the user opts in with
/// <c>csf_rule_&lt;id&gt; = true</c>. Lives in <c>Csf.Domain</c> (alongside
/// <see cref="StyleKeyAliases"/>) because "which rules default off" is a pure config fact
/// over plain string ids — no Roslyn, no rule-pipeline dependency. Consulted by BOTH
/// <see cref="CsfOptions.Default"/> (single-file / null-resolver mode) and
/// <c>Csf.Workspace.CsfConfigResolver</c> (the resolved per-file config), so every consumer
/// of <see cref="CsfOptions.DisabledRuleIds"/> — the semantic pipeline filter,
/// <c>HasCrossFileRules</c>, the cache-key fingerprint — agrees the rule is off without an
/// explicit enable.
/// </summary>
/// <remarks>
/// <c>unused_private_member</c> (csf's first <c>RuleScope.CrossFile</c> rule, which removes
/// a private member on PROVEN non-usage) ships off until its validation gate is green — the
/// 20-repo build check is structurally blind to a member reached only via
/// reflection/serialization, so the default flips on only after the runtime test-suite gate
/// (MediatR canary) passes. The toggle exists from day one.
/// </remarks>
public static class DefaultDisabledRules
{
    /// <summary>The rule ids disabled by default. Ordinal, case-sensitive (rule ids are snake_case).</summary>
    public static IReadOnlySet<string> Ids { get; }
        = new HashSet<string>(StringComparer.Ordinal)
{
    "unused_private_member",
};
}
