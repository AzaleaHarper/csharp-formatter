using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Ambient, render-scoped state for the tree being rendered: its <see cref="SemanticModel"/>
/// and the layout gates. The visitors are static, and threading this through every
/// <c>Build</c> signature would touch the whole visitor surface, so
/// <see cref="CSharpDocBuilder"/> opens a scope for one render instead.
/// </summary>
/// <remarks>
/// The model is bound to the rewritten tree the renderer walks, so symbol lookups on it
/// resolve; <see cref="Current"/> is null in file-only mode. The slots are
/// <see cref="AsyncLocal{T}"/>-backed so the parallel per-file formatting loop keeps each
/// file's state in its own async flow.
/// </remarks>
internal static class SemanticContext
{
    // Inverted (the AsyncLocal default, false, means allowed) because an unentered scope must
    // leave newlines in interpolations allowed.
    private static readonly AsyncLocal<bool> ForbidNewlinesInInterpolationsSlot
        = new();

    private static readonly AsyncLocal<bool> InFlatInterpolationHoleSlot
        = new();

    private static readonly AsyncLocal<bool> SeparateImportDirectiveGroupsSlot
        = new();

    private static readonly AsyncLocal<SemanticModel?> Slot
        = new();

    private static readonly AsyncLocal<IReadOnlySet<string>?> ValueNamesSlot
        = new();

    /// <summary>Gets the model for the tree being rendered, or null.</summary>
    public static SemanticModel? Current
        => Slot.Value;

    /// <summary>
    /// True while the layout is building the expression of an interpolation hole that must
    /// stay on one line (a hole below C# 11). Breakers that commit to a multi-line shape at
    /// build time — chiefly the chain chopper, which hard-breaks a ≥2-link chain regardless
    /// of width — consult this and fall back to their inline form so the hole never wraps.
    /// </summary>
    public static bool InFlatInterpolationHole
        => InFlatInterpolationHoleSlot.Value;

    /// <summary>
    /// True while the C# of a view is laid out, two spaces a level (spec § 13).
    /// </summary>
    public static bool IsInView
        => ValueNamesSlot.Value is not null;

    /// <summary>
    /// Gets whether the tree being rendered may carry a newline inside an interpolation hole
    /// (C# 11); below C# 11 <see cref="InterpolatedStringVisitor"/> keeps each hole on one line
    /// to avoid CS8967. True when no scope is entered.
    /// </summary>
    public static bool NewlinesInInterpolationsAllowed
        => !ForbidNewlinesInInterpolationsSlot.Value;

    /// <summary>
    /// Gets whether the tree being rendered separates using-directive groups with a blank
    /// line (<c>dotnet_separate_import_directive_groups</c>). False when no scope is entered.
    /// </summary>
    public static bool SeparateImportDirectiveGroups
        => SeparateImportDirectiveGroupsSlot.Value;

    /// <summary>
    /// Opens a render scope; disposing it restores the previous values, so nested renders
    /// behave.
    /// </summary>
    public static Scope Enter(
        SemanticModel? model,
        bool newlinesInInterpolationsAllowed = true,
        bool separateImportDirectiveGroups = false)
        => new(
            model,
            newlinesInInterpolationsAllowed,
            separateImportDirectiveGroups);

    /// <summary>
    /// Opens a scope in which <see cref="InFlatInterpolationHole"/> is true; disposing it
    /// restores the previous value, so nested holes behave.
    /// </summary>
    public static FlatHoleScope EnterFlatInterpolationHole()
        => new();

    /// <summary>
    /// Opens the scope of a view, in which <see cref="IsKnownValue"/> goes by <paramref name="names"/>;
    /// disposing it restores the previous names.
    /// </summary>
    public static ViewScope EnterView(
        IReadOnlySet<string> names)
        => new(names);

    /// <summary>
    /// Whether <paramref name="name"/>, however it is capitalised, is known to name a value:
    /// <c>Model</c> and <c>Html</c> in a view.
    /// </summary>
    public static bool IsKnownValue(
        string name)
        => ValueNamesSlot.Value is { } names
        && names.Contains(name);

    internal readonly struct FlatHoleScope
        : IDisposable
    {
        private readonly bool _isPrevious;

        public FlatHoleScope()
        {
            _isPrevious
                = InFlatInterpolationHoleSlot.Value;

            InFlatInterpolationHoleSlot.Value
                = true;
        }

        public void Dispose()
            => InFlatInterpolationHoleSlot.Value = _isPrevious;
    }

    internal readonly struct Scope
        : IDisposable
    {
        private readonly bool _isPreviousForbidNewlines;

        private readonly bool _isPreviousSeparate;

        private readonly SemanticModel? _previousModel;

        public Scope(
            SemanticModel? model,
            bool newlinesInInterpolationsAllowed,
            bool separateImportDirectiveGroups)
        {
            _isPreviousForbidNewlines
                = ForbidNewlinesInInterpolationsSlot.Value;

            _isPreviousSeparate
                = SeparateImportDirectiveGroupsSlot.Value;

            _previousModel
                = Slot.Value;

            ForbidNewlinesInInterpolationsSlot.Value
                = !newlinesInInterpolationsAllowed;

            SeparateImportDirectiveGroupsSlot.Value
                = separateImportDirectiveGroups;

            Slot.Value
                = model;
        }

        public void Dispose()
        {
            ForbidNewlinesInInterpolationsSlot.Value
                = _isPreviousForbidNewlines;

            SeparateImportDirectiveGroupsSlot.Value
                = _isPreviousSeparate;

            Slot.Value
                = _previousModel;
        }
    }

    internal readonly struct ViewScope
        : IDisposable
    {
        private readonly IReadOnlySet<string>? _previous;

        public ViewScope(
            IReadOnlySet<string> names)
        {
            _previous
                = ValueNamesSlot.Value;

            ValueNamesSlot.Value
                = names;
        }

        public void Dispose()
            => ValueNamesSlot.Value = _previous;
    }
}
