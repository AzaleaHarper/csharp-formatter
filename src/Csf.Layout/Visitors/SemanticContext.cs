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
    private const string DefaultIndentUnit
        = "    ";

    /// <summary>The space columns a tab indent counts for when a line's indent is read back.</summary>
    private const int TabWidth
        = 4;

    // Inverted (the AsyncLocal default, false, means allowed) because an unentered scope must
    // leave newlines in interpolations allowed.
    private static readonly AsyncLocal<bool> ForbidNewlinesInInterpolationsSlot
        = new();

    private static readonly AsyncLocal<string?> IndentUnitSlot
        = new();

    // Boxed once per scope so the width is set with the unit and read without recomputing it.
    private static readonly AsyncLocal<int?> IndentUnitWidthSlot
        = new();

    private static readonly AsyncLocal<bool> InFlatInterpolationHoleSlot
        = new();

    private static readonly AsyncLocal<LambdaBodyDocs?> LambdaBodyDocsSlot
        = new();

    private static readonly AsyncLocal<bool> SeparateImportDirectiveGroupsSlot
        = new();

    private static readonly AsyncLocal<SemanticModel?> Slot
        = new();

    /// <summary>Gets the model for the tree being rendered, or null.</summary>
    public static SemanticModel? Current
        => Slot
            .Value;

    /// <summary>
    /// True while the layout is building the expression of an interpolation hole that must
    /// stay on one line (a hole below C# 11). Breakers that commit to a multi-line shape at
    /// build time — chiefly the chain chopper, which hard-breaks a ≥2-link chain regardless
    /// of width — consult this and fall back to their inline form so the hole never wraps.
    /// </summary>
    public static bool InFlatInterpolationHole
        => InFlatInterpolationHoleSlot
            .Value;

    /// <summary>
    /// Gets one indentation level as text, from the file's <c>indent_style</c> and
    /// <c>indent_size</c>: a tab, or that many spaces; four spaces when no scope set it.
    /// </summary>
    public static string IndentUnit
        => IndentUnitSlot
            .Value
            ?? DefaultIndentUnit;

    /// <summary>
    /// Gets the number of space columns one <see cref="IndentUnit"/> covers:
    /// <see cref="TabWidth"/> for a tab, else the unit's length. Computed once per
    /// <see cref="Scope"/>, so a probe that reads it per line
    /// (<see cref="DocShape.LastLineIndent"/>) does no string compare.
    /// </summary>
    public static int IndentUnitWidth
        => IndentUnitWidthSlot
            .Value
            ?? DefaultIndentUnit
                .Length;

    /// <summary>
    /// Gets the lambda-body layouts of the current <see cref="Scope"/>; null outside a scope,
    /// where every form lays its body out.
    /// </summary>
    public static LambdaBodyDocs? LambdaBodies
        => LambdaBodyDocsSlot
            .Value;

    /// <summary>
    /// Gets whether the tree being rendered may carry a newline inside an interpolation hole
    /// (C# 11); below C# 11 <see cref="InterpolatedStringVisitor"/> keeps each hole on one line
    /// to avoid CS8967. True when no scope is entered.
    /// </summary>
    public static bool NewlinesInInterpolationsAllowed
        => !ForbidNewlinesInInterpolationsSlot
            .Value;

    /// <summary>
    /// Gets whether the tree being rendered separates using-directive groups with a blank
    /// line (<c>dotnet_separate_import_directive_groups</c>). False when no scope is entered.
    /// </summary>
    public static bool SeparateImportDirectiveGroups
        => SeparateImportDirectiveGroupsSlot
            .Value;

    /// <summary>
    /// Opens a render scope; disposing it restores the previous values, so nested renders
    /// behave.
    /// </summary>
    public static Scope Enter(
        SemanticModel? model,
        string? indentUnit = null,
        bool newlinesInInterpolationsAllowed = true,
        bool separateImportDirectiveGroups = false)
        => new(
            indentUnit,
            model,
            newlinesInInterpolationsAllowed,
            separateImportDirectiveGroups);

    /// <summary>
    /// Opens a scope in which <see cref="InFlatInterpolationHole"/> is true; disposing it
    /// restores the previous value, so nested holes behave.
    /// </summary>
    public static FlatHoleScope EnterFlatInterpolationHole()
        => new();

    private static int WidthOf(
        string indentUnit)
        => indentUnit == "\t"
            ? TabWidth
            : indentUnit
                .Length;

    internal readonly struct FlatHoleScope
        : IDisposable
    {
        private readonly bool _isPrevious;

        public FlatHoleScope()
        {
            _isPrevious
                = InFlatInterpolationHoleSlot
                    .Value;

            InFlatInterpolationHoleSlot
                .Value
                = true;
        }

        public void Dispose()
            => InFlatInterpolationHoleSlot
                .Value = _isPrevious;
    }

    internal readonly struct Scope
        : IDisposable
    {
        private readonly bool _isPreviousForbidNewlines;

        private readonly bool _isPreviousSeparate;

        private readonly LambdaBodyDocs? _previousLambdaBodies;

        private readonly SemanticModel? _previousModel;

        private readonly string? _previousIndentUnit;

        private readonly int? _previousIndentUnitWidth;

        public Scope(
            string? indentUnit,
            SemanticModel? model,
            bool newlinesInInterpolationsAllowed,
            bool separateImportDirectiveGroups)
        {
            _previousIndentUnit
                = IndentUnitSlot
                    .Value;

            _previousIndentUnitWidth
                = IndentUnitWidthSlot
                    .Value;

            IndentUnitSlot
                .Value
                = indentUnit;

            IndentUnitWidthSlot
                .Value
                = indentUnit is null
                    ? null
                    : WidthOf(
                        indentUnit);

            _isPreviousForbidNewlines
                = ForbidNewlinesInInterpolationsSlot
                    .Value;

            _isPreviousSeparate
                = SeparateImportDirectiveGroupsSlot
                    .Value;

            _previousModel
                = Slot
                    .Value;

            _previousLambdaBodies
                = LambdaBodyDocsSlot
                    .Value;

            ForbidNewlinesInInterpolationsSlot
                .Value
                = !newlinesInInterpolationsAllowed;

            LambdaBodyDocsSlot
                .Value
                = new LambdaBodyDocs();

            SeparateImportDirectiveGroupsSlot
                .Value
                = separateImportDirectiveGroups;

            Slot
                .Value
                = model;
        }

        public void Dispose()
        {
            IndentUnitSlot
                .Value
                = _previousIndentUnit;

            IndentUnitWidthSlot
                .Value
                = _previousIndentUnitWidth;

            ForbidNewlinesInInterpolationsSlot
                .Value
                = _isPreviousForbidNewlines;

            SeparateImportDirectiveGroupsSlot
                .Value
                = _isPreviousSeparate;

            Slot
                .Value
                = _previousModel;

            LambdaBodyDocsSlot
                .Value
                = _previousLambdaBodies;
        }
    }
}
