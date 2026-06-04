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
/// <c>HasCrossFileRules</c>, the cache-key fingerprint — agrees on the default-off set without
/// an explicit enable.
/// </summary>
/// <remarks>
/// The set is EMPTY: every registered rule now ships ON by default. <c>unused_private_member</c>
/// (csf's first <c>RuleScope.CrossFile</c> rule, which removes a private member on PROVEN
/// non-usage) was the last default-off entry; it shipped off only until its validation gate was
/// green — the 20-repo build check is structurally blind to a member reached via
/// reflection/serialization, so the flip waited on the runtime test-suite gate (the MediatR
/// canary, now passing). It is still disablable per file via <c>csf_rule_unused_private_member =
/// false</c> (or <c>dotnet_diagnostic.IDE0051.severity = none</c>). The off-by-default mechanism
/// itself is retained for any future rule that needs to ship dark.
/// </remarks>
public static class DefaultDisabledRules
{
    /// <summary>The rule ids disabled by default. Ordinal, case-sensitive (rule ids are snake_case). Empty — every registered rule ships ON.</summary>
    public static IReadOnlySet<string> Ids { get; }
        = new HashSet<string>(StringComparer.Ordinal);
}
