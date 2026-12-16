using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// An ambient holder for the render-scoped state of the tree currently being rendered:
/// its <see cref="SemanticModel"/> and the language-version gates the layout visitors
/// need. The layout visitors are all <c>static</c> and threading this state through every
/// <c>Build</c> signature would touch the whole visitor surface; instead
/// <see cref="CSharpDocBuilder.Build(Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax, SemanticModel?, bool, bool)"/>
/// opens a scope for the duration of one render and the visitors that need it read it.
/// </summary>
/// <remarks>
/// The model — when present — is bound to the <em>rewritten</em> tree the renderer
/// walks, so <see cref="SemanticModel.GetSymbolInfo(SyntaxNode, System.Threading.CancellationToken)"/>
/// lookups on chain receivers resolve. When no model is available (file-only mode, or a
/// direct visitor unit test) <see cref="Current"/> is null and the chain-chop layer
/// falls back to the identifier-casing heuristic.
/// <para>
/// The slots are <see cref="System.Threading.AsyncLocal{T}"/>-backed so the CLI's parallel
/// per-file formatting loop keeps each file's state isolated to its own async flow.
/// </para>
/// </remarks>
internal static class SemanticContext
{
    private const string DefaultIndentUnit
        = "    ";

    /// <summary>The space columns a tab indent counts for when a line's indent is read back.</summary>
    private const int TabWidth
        = 4;

    // Stored inverted (default false = "allowed") because AsyncLocal<bool> defaults to
    // false: an unentered scope (file-only mode, direct visitor unit tests) must leave
    // newlines-in-interpolations ALLOWED so csf's default behaviour is unchanged.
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

    /// <summary>The model for the tree currently being rendered, or null.</summary>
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
    /// One indentation level as text, the file's <c>indent_style</c> and <c>indent_size</c>:
    /// a tab, or that many spaces. Four spaces when no scope set it. The chopped links of a
    /// chain carry their indent as text (<see cref="ChainChop"/>), which followed neither
    /// option before (audit L2, 2026-12-13: tabs plus four spaces; four spaces under a size
    /// of two).
    /// </summary>
    public static string IndentUnit
        => IndentUnitSlot
            .Value
            ?? DefaultIndentUnit;

    /// <summary>
    /// The number of space columns one <see cref="IndentUnit"/> covers: <see cref="TabWidth"/>
    /// for a tab, else the unit's length. Computed once per <see cref="Scope"/>, so a probe
    /// that reads it per line (<see cref="DocShape.LastLineIndent"/>) does no string compare.
    /// </summary>
    public static int IndentUnitWidth
        => IndentUnitWidthSlot
            .Value
            ?? DefaultIndentUnit
                .Length;

    /// <summary>
    /// The lambda-body layouts built so far in the current <see cref="Scope"/>, one per body
    /// (<see cref="LambdaBodyDocs"/>); null outside a scope, where every form lays its body out.
    /// </summary>
    public static LambdaBodyDocs? LambdaBodies
        => LambdaBodyDocsSlot
            .Value;

    /// <summary>
    /// Whether the tree currently being rendered may carry a newline inside a non-verbatim
    /// interpolated-string hole (a C# 11 feature). False for a file whose project is below
    /// C# 11 — <see cref="InterpolatedStringVisitor"/> then keeps each hole on one line to
    /// avoid CS8967. True when no scope is entered.
    /// </summary>
    public static bool NewlinesInInterpolationsAllowed
        => !ForbidNewlinesInInterpolationsSlot
            .Value;

    /// <summary>
    /// Whether the tree being rendered separates using-directive groups (by root namespace
    /// segment) with a blank line — dotnet_separate_import_directive_groups. False (no blanks)
    /// when no scope is entered, so csf's default is unchanged.
    /// </summary>
    public static bool SeparateImportDirectiveGroups
        => SeparateImportDirectiveGroupsSlot
            .Value;

    /// <summary>
    /// Opens a render scope binding <paramref name="model"/> as the ambient model,
    /// <paramref name="newlinesInInterpolationsAllowed"/> as the interpolation gate, and
    /// <paramref name="separateImportDirectiveGroups"/> as the using-group separator flag.
    /// Disposing the returned scope restores the previous values, so nested renders and
    /// the no-model case both behave.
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
    /// Opens a scope in which <see cref="InFlatInterpolationHole"/> is true, around the
    /// build of one flat-only interpolation hole's expression. Disposing restores the
    /// previous value so nested holes behave.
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
            => InFlatInterpolationHoleSlot.Value = _isPrevious;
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
