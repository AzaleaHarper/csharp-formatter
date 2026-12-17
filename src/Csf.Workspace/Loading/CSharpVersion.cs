namespace Csf.Workspace.Loading;

/// <summary>
/// A C# language feature whose emission csf gates on a project's effective language
/// version — emitting it under an older version is a compile error (spec § 12).
/// </summary>
public enum LanguageFeature
{
    /// <summary>Collection expressions (<c>int[] x = [1, 2]</c>) — C# 12, else CS8652.</summary>
    CollectionExpressions,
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
    /// <summary>The bare target-typed <c>default</c> literal (<c>T x = default</c>) — C# 7.1, else CS8107.</summary>
    TargetTypedDefault,
    /// <summary>Target-typed <c>new()</c> (<c>T x = new()</c>) — C# 9, else CS8400.</summary>
    TargetTypedNew,
    /// <summary>The type pattern outside an <c>is</c> (<c>case Point:</c>) — C# 9, else CS8400.</summary>
    TypePattern,
}

/// <summary>
/// A project's effective C# language version, which answers whether a
/// <see cref="LanguageFeature"/> may be emitted. A new gate is one enum member plus one
/// arm in <see cref="MinimumMajorFor"/>, not a boolean threaded through the loader.
/// </summary>
public readonly record struct CSharpVersion(
    int Major)
{
    public bool Allows(
        LanguageFeature feature)
        => Major
        >= MinimumMajorFor(
            feature);

    // A feature with no arm throws rather than gating at major 0; a test walks every
    // enum member, so the omission fails in CI rather than at format time.
    private static int MinimumMajorFor(
        LanguageFeature feature)
        => feature switch
        {
            LanguageFeature.CollectionExpressions => 12,
            LanguageFeature.FileScopedNamespaces => 10,
            LanguageFeature.NewlinesInInterpolations => 11,
            LanguageFeature.NotPattern => 9,
            LanguageFeature.RawStringLiterals => 11,
            LanguageFeature.SwitchExpression => 8,
            // A C# 7.1 feature, but this type knows only the major version, so it gates at
            // 8: the rewrite is forgone on C# 7.1–7.3 projects rather than emitted where
            // it would not compile.
            LanguageFeature.TargetTypedDefault => 8,
            LanguageFeature.TargetTypedNew => 9,
            LanguageFeature.TypePattern => 9,
            _ => throw new ArgumentOutOfRangeException(
                nameof(feature),
                feature,
                "No minimum C# version is mapped for this language feature."),
        };
}
