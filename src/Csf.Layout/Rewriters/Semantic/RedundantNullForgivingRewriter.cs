using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Drops a null-forgiving <c>!</c> that suppresses no warning: the operand is provably non-null
/// where it is used (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// Removing a <c>!</c> can at most bring back the nullable warning it suppressed, never change
/// meaning or break the build. A non-nullable value type converted to a value type at the use
/// site folds without analysis, since CS86xx warnings track reference nullability only. A
/// reference type folds only when stripping that one <c>!</c> and re-binding adds no nullable
/// warning over the original tree's baseline: <see cref="SemanticModel.GetTypeInfo"/> on the
/// operand of a <c>!</c> always reports <see cref="NullableFlowState.NotNull"/> (Roslyn flows the
/// suppression into the operand's type), so no flow state can tell a redundant <c>!</c> from a
/// load-bearing one. Any doubt keeps the <c>!</c>: csf's compilation can be incomplete, so only
/// positive proof counts.
/// </para>
/// <para>
/// The rule gates itself rather than needing a nullable-enabled gate in the pipeline: a
/// nullable-disabled compilation emits no nullable warnings, so the strip-diff would strip every
/// reference-type <c>!</c>, and a nullable-enabled sibling framework of the same file could then
/// warn. Such a compilation reports reference types as <see cref="NullableAnnotation.None"/>, and
/// the reference-type branch requires a non-oblivious annotation. The multi-framework fold and
/// the approximate-references floor are those of <see cref="RedundantCastRewriter"/>.
/// </para>
/// </remarks>
public sealed class RedundantNullForgivingRewriter
    : CSharpSyntaxRewriter
{
    // The baseline is the same for every `!` in the file under a given model, so it is bound once
    // per model rather than once per `!`. The rewriter is built per file and visited on one
    // thread, so the dictionary needs no synchronisation.
    private readonly Dictionary<SemanticModel, FileBaseline> _baselineByModel
        = new();

    private readonly bool _isReferencesAreApproximate;

    private readonly SemanticModel _model;

    // Element 0 is the primary bound model; the rest are the file's models in the project's other
    // framework compilations.
    private readonly IReadOnlyList<SemanticModel> _models;

    public RedundantNullForgivingRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <param name="models">
    /// Element 0 is the primary bound model, which decides the self-gates; the rest are this
    /// file's models in the project's other framework compilations.
    /// </param>
    /// <param name="referencesAreApproximate">
    /// True when any framework was compiled against host-fallback references, so no reference-type
    /// <c>!</c> can be proven redundant.
    /// </param>
    public RedundantNullForgivingRewriter(
        IReadOnlyList<SemanticModel> models,
        bool referencesAreApproximate = false)
    {
        ArgumentNullException
            .ThrowIfNull(
                models);

        if (models.Count == 0)
        {
            throw new ArgumentException(
                """At least one semantic model is required (element 0 is the primary bound model).""",
                nameof(models));
        }

        _models
            = models;

        _model
            = models[0];

        _isReferencesAreApproximate
            = referencesAreApproximate;
    }

    public override SyntaxNode? VisitPostfixUnaryExpression(
        PostfixUnaryExpressionSyntax node)
    {
        var postfixUnaryExpressionSyntax
            = (PostfixUnaryExpressionSyntax)base
                .VisitPostfixUnaryExpression(
                    node)!;

        if (!IsSuppressNullableWarning(
            node))
        {
            return postfixUnaryExpressionSyntax;
        }

        // Binding reads the original node; the visited operand is returned so inner rewrites
        // survive.
        if (!OperandIsProvablyNonNull(
            node))
        {
            return postfixUnaryExpressionSyntax;
        }

        return postfixUnaryExpressionSyntax
            .Operand
            .WithTriviaFrom(
                postfixUnaryExpressionSyntax);
    }

    private static bool IsSuppressNullableWarning(
        PostfixUnaryExpressionSyntax node)
        => node
            .IsKind(
                SyntaxKind.SuppressNullableWarningExpression);

    private bool OperandIsProvablyNonNull(
        PostfixUnaryExpressionSyntax node)
    {
        var typeInfo
            = _model
                .GetTypeInfo(
                    node
                        .Operand);

        var iTypeSymbol
            = typeInfo
                .Type;

        if (iTypeSymbol is null
            || iTypeSymbol
                .TypeKind is TypeKind.Error
                    or TypeKind.Dynamic)
        {
            return false;
        }

        if (iTypeSymbol
            .IsValueType)
        {
            if (IsNullableValueType(
                iTypeSymbol))
            {
                return false;
            }

            if (OperandConvertsToValueType(
                node))
            {
                return true;
            }
        }

        if (IsObliviousNullableContext(
            typeInfo))
        {
            return false;
        }

        return RemovingSuppressionAddsNoNullableWarning(
            node);
    }

    private static bool IsNullableValueType(
        ITypeSymbol type)
        => type is INamedTypeSymbol
        {
            OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
        };

    // The converted type, not the operand's own: a value type that converts to a reference type
    // at the use site (`StringValues` to `string?` feeding a non-null parameter) can carry a
    // load-bearing `!` on that conversion, so it goes through the strip-diff instead.
    private bool OperandConvertsToValueType(
        PostfixUnaryExpressionSyntax node)
        => _model
            .GetTypeInfo(
                node)
            .ConvertedType is
        {
            IsValueType: true
        };

    // A nullable-disabled compilation reports reference types as None and emits no nullable
    // warnings, so the strip-diff would prove nothing there.
    private static bool IsObliviousNullableContext(
        TypeInfo typeInfo)
        => typeInfo.Nullability.Annotation == NullableAnnotation.None;

    private bool RemovingSuppressionAddsNoNullableWarning(
        PostfixUnaryExpressionSyntax node)
    {
        // Under approximate references the models carry the host's nullable annotations, not the
        // framework's own, so a reference-type redundancy cannot be proven.
        if (_isReferencesAreApproximate)
        {
            return false;
        }

        var boundTree
            = node
                .SyntaxTree;

        // The annotation finds the surviving operand in the stripped tree's coordinates; it
        // carries no text, so it cannot change a diagnostic either path compares.
        SyntaxAnnotation syntaxAnnotation
            = new();

        var strippedTree
            = boundTree
                .GetRoot()
                .ReplaceNode(
                    node,
                    node
                        .Operand
                        .WithTriviaFrom(
                            node)
                        .WithAdditionalAnnotations(
                            syntaxAnnotation))
                .SyntaxTree;

        var isolatedMemberSpan
            = IsolatedMemberSpanIn(
                node,
                strippedTree,
                syntaxAnnotation);

        return _models
            .All(
                model => StripAddsNoNullableWarningUnder(
                    boundTree,
                    isolatedMemberSpan,
                    model,
                    strippedTree));
    }

    // The span is taken in the stripped tree, where positions after the `!` have shifted. For
    // an accessor candidate it is the whole property declaration, a safe superset: the strip
    // cannot add a warning to the sibling initializer (that couples to the constructors, not the
    // accessor) and under the fast path's empty baseline the initializer has no warning to
    // false-veto on.
    private static TextSpan? IsolatedMemberSpanIn(
        PostfixUnaryExpressionSyntax node,
        SyntaxTree strippedTree,
        SyntaxAnnotation syntaxAnnotation)
    {
        if (!IsInIsolatedMemberBody(
            node))
        {
            return null;
        }

        return strippedTree
            .GetRoot()
            .GetAnnotatedNodes(
                syntaxAnnotation)
            .Single()
            .FirstAncestorOrSelf<MemberDeclarationSyntax>()!
            .FullSpan;
    }

    // Roslyn's nullable flow analysis is intra-member, so a `!` in one of these positions can only
    // change warnings reported inside its member's span (local functions and lambdas are analysed
    // with the member). A constructor initializer qualifies because it is analysed with the
    // constructor body after the field initializers, and C# forbids it to reference instance
    // members anyway. The positions nullable analysis couples across members do not qualify: a
    // field, property or event initializer (analysed with the constructors), a primary-constructor
    // or base-list argument, a top-level statement (all form one synthesized Main), a parameter
    // default and an attribute argument.
    private static bool IsInIsolatedMemberBody(
        PostfixUnaryExpressionSyntax node)
    {
        foreach (var ancestor in node
            .Ancestors())
        {
            switch (ancestor)
            {
                case AccessorDeclarationSyntax accessorDeclarationSyntax:
                {
                    return IsWithin(
                        accessorDeclarationSyntax
                            .Body,
                        node)
                        || IsWithin(
                            accessorDeclarationSyntax
                                .ExpressionBody,
                            node);
                }
                case ConstructorDeclarationSyntax constructorDeclarationSyntax:
                {
                    return IsWithin(
                        constructorDeclarationSyntax
                            .Body,
                        node)
                        || IsWithin(
                            constructorDeclarationSyntax
                                .ExpressionBody,
                            node)
                        || IsWithin(
                            constructorDeclarationSyntax
                                .Initializer,
                            node);
                }
                case BaseMethodDeclarationSyntax baseMethodDeclarationSyntax:
                {
                    return IsWithin(
                        baseMethodDeclarationSyntax
                            .Body,
                        node)
                        || IsWithin(
                            baseMethodDeclarationSyntax
                                .ExpressionBody,
                            node);
                }
                case IndexerDeclarationSyntax indexerDeclarationSyntax:
                {
                    return IsWithin(
                        indexerDeclarationSyntax
                            .ExpressionBody,
                        node);
                }
                case PropertyDeclarationSyntax propertyDeclarationSyntax:
                {
                    return IsWithin(
                        propertyDeclarationSyntax
                            .ExpressionBody,
                        node);
                }
                case MemberDeclarationSyntax:
                {
                    return false;
                }
            }
        }

        return false;
    }

    private static bool IsWithin(
        SyntaxNode? container,
        PostfixUnaryExpressionSyntax node)
        => container is not null
            && container
                .Span
                .Contains(
                    node
                        .Span);

    // Baseline and candidate are both bound in this model's compilation from the same bound tree,
    // so the only variable is the strip itself under this framework's references. A baseline that
    // binds with any error keeps the `!`: the compiler suppresses nullable analysis around unbound
    // code (an argument that maps to no parameter gets no CS8604), so the warning the `!` guards
    // can be absent from both sides while real in a clean build.
    private bool StripAddsNoNullableWarningUnder(
        SyntaxTree boundTree,
        TextSpan? isolatedMemberSpan,
        SemanticModel model,
        SyntaxTree strippedTree)
    {
        var fileBaseline
            = BaselineOf(
                boundTree,
                model);

        if (fileBaseline
            .HasErrors)
        {
            return false;
        }

        // Fast path, same verdict as the whole-tree diff: with a warning-free baseline, "no
        // nullable warning anywhere in the stripped tree" equals "none in the member's span",
        // because the analysis outside the member is untouched. With a non-empty baseline the
        // equivalence breaks (a baseline warning whose span shifted past the strip point reads as
        // new), so only the exact path runs then.
        if (fileBaseline.NullableWarnings.Count == 0
            && isolatedMemberSpan is { } textSpan)
        {
            return MemberSpanBindsNullableCleanUnder(
                model,
                strippedTree,
                textSpan);
        }

        return NullableWarningsBinding(
            model,
            strippedTree)
            .All(
                fileBaseline
                    .NullableWarnings
                    .Contains);
    }

    private FileBaseline BaselineOf(
        SyntaxTree boundTree,
        SemanticModel model)
    {
        if (_baselineByModel
            .TryGetValue(
                model,
                out var cached))
        {
            return cached;
        }

        var diagnostics
            = BindingOf(
                model,
                boundTree)
                .GetDiagnostics();

        FileBaseline fileBaseline
            = new(
                HasErrors: diagnostics
                    .Any(
                        diagnostic => diagnostic
                            .Severity
                            == DiagnosticSeverity.Error),
                NullableWarnings: diagnostics
                    .Where(
                        IsNullableWarning)
                    .Select(
                        NullableWarningFingerprint)
                    .ToHashSet());

        _baselineByModel[model]
            = fileBaseline;

        return fileBaseline;
    }

    private static bool MemberSpanBindsNullableCleanUnder(
        SemanticModel model,
        SyntaxTree strippedTree,
        TextSpan textSpan)
        => !BindingOf(
            model,
            strippedTree)
            .GetDiagnostics(
                textSpan)
            .Any(
                IsNullableWarning);

    private static IEnumerable<string> NullableWarningsBinding(
        SemanticModel model,
        SyntaxTree tree)
        => BindingOf(
            model,
            tree)
            .GetDiagnostics()
            .Where(
                IsNullableWarning)
            .Select(
                NullableWarningFingerprint);

    // A framework that reads at another C# version binds the text parsed again at that version:
    // the same text, so the warning spans compare, read as that framework's build reads it.
    private static SemanticModel BindingOf(
        SemanticModel model,
        SyntaxTree tree)
        => CompilationVersion
            .ModelFor(
                model
                    .Compilation,
                model
                    .SyntaxTree,
                tree);

    private static bool IsNullableWarning(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Warning
            && diagnostic
                .Id
                .StartsWith(
                    "CS86",
                    StringComparison.Ordinal);

    private static string NullableWarningFingerprint(
        Diagnostic diagnostic)
        => $"{diagnostic.Id}@{diagnostic.Location.SourceSpan}";

    private sealed record FileBaseline(
        bool HasErrors,
        HashSet<string> NullableWarnings);
}
