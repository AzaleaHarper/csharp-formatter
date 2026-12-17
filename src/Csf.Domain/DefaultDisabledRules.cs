namespace Csf.Domain;

/// <summary>
/// The csf rule ids that ship off unless the user opts in with
/// <c>csf_rule_&lt;id&gt; = true</c>. A pure config fact over plain string ids, so it lives in
/// <c>Csf.Domain</c>, where both <see cref="CsfOptions.Default"/> (no resolver) and
/// <c>Csf.Workspace.CsfConfigResolver</c> read it and agree on the default-off set.
/// </summary>
/// <remarks>
/// Empty: every registered rule ships on. The set stays for a future rule that must ship dark
/// until it is proven.
/// </remarks>
public static class DefaultDisabledRules
{
    /// <summary>Ordinal, case-sensitive: rule ids are snake_case.</summary>
    public static IReadOnlySet<string> Ids { get; }
        = new HashSet<string>(
            StringComparer.Ordinal);
}
