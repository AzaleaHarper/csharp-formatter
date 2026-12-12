namespace Csf.Workspace.Loading;

/// <summary>
/// A C# language feature whose emission csf gates on a project's effective language
/// version — emitting it under an older version is a compile error (spec § 4.12).
/// </summary>
public enum LanguageFeature
{
    /// <summary>File-scoped namespaces (<c>namespace X;</c>) — C# 10, else CS8370.</summary>
    FileScopedNamespaces,
    /// <summary>Newlines inside non-verbatim interpolation holes — C# 11, else CS8967.</summary>
    NewlinesInInterpolations,
    /// <summary>The negated constant pattern (<c>is not null</c>) — C# 9, else CS8370.</summary>
    NotPattern,
    /// <summary>Raw string literals (<c>"""…"""</c>) — C# 11, else CS8936 / CS8967.</summary>
    RawStringLiterals,
    /// <summary>The switch expression (<c>x switch { … }</c>) — C# 8, else CS8400.</summary>
    SwitchExpression,
    /// <summary>
    /// The bare target-typed <c>default</c> literal (<c>T x = default</c>) — actually a
    /// C# 7.1 feature (else CS8107), gated at major 8 below; see
    /// <see cref="CSharpVersion.MinimumMajorFor"/>.
    /// </summary>
    TargetTypedDefault,
    /// <summary>Target-typed <c>new()</c> (<c>T x = new()</c>) — C# 9, else CS8400.</summary>
    TargetTypedNew,
}

/// <summary>
/// A project's effective C# language version, expressed as a value object that answers
/// whether a given <see cref="LanguageFeature"/> may be emitted. Centralizing the
/// feature → minimum-version mapping here means a new gate is one
/// <see cref="LanguageFeature"/> member plus one arm in <see cref="MinimumMajorFor"/> —
/// not a parallel boolean threaded through <c>ProjectFile</c>, <c>WorkspaceModel</c>,
/// <c>SemanticModelProvider</c>, and the CLI.
/// </summary>
public readonly record struct CSharpVersion(
    int Major)
{
    public bool Allows(
        LanguageFeature feature)
        => Major >= MinimumMajorFor(feature);

    // A LanguageFeature with no mapping throws rather than silently gating to major 0.
    // The Every_Feature_Has_A_Minimum_Version test exercises every enum member, so a new
    // feature added without an arm here fails in CI rather than at format time.
    private static int MinimumMajorFor(
        LanguageFeature feature)
        => feature switch
        {
            LanguageFeature.FileScopedNamespaces => 10,
            LanguageFeature.NewlinesInInterpolations => 11,
            LanguageFeature.NotPattern => 9,
            LanguageFeature.RawStringLiterals => 11,
            LanguageFeature.SwitchExpression => 8,
            // The bare `default` literal is a C# 7.1 feature (emitting it under an older
            // version is CS8107), but csf's CSharpVersion is major-version-only and cannot
            // express 7.1, so we gate conservatively at major 8: 8+ certainly supports it.
            // This only forgoes the cleanup on rare C# 7.1–7.3 projects; it never emits the
            // literal where it is unsupported.
            LanguageFeature.TargetTypedDefault => 8,
            LanguageFeature.TargetTypedNew => 9,
            _ =>
                throw new ArgumentOutOfRangeException(
                    nameof(feature),
                    feature,
                    "No minimum C# version is mapped for this language feature."),
        };
}
