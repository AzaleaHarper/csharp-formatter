using System.Collections.Frozen;
using Csf.Domain;
using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout;

/// <summary>
/// Top-level entry: takes a Roslyn <see cref="CompilationUnitSyntax"/> and produces a
/// <see cref="Doc"/> ready for the renderer. Plan 2 scope: usings + file-scoped namespace
/// + every type-level construct (classes / structs / records / interfaces / enums /
/// delegates / nested types) modulo body content (Phase C/D). Throws
/// <see cref="NotImplementedException"/> for unsupported constructs.
/// </summary>
public static class CSharpDocBuilder
{
    /// <summary>
    /// Builds the <see cref="Doc"/> for a (already-rewritten) compilation unit. The
    /// optional <paramml name="model"/> — when supplied — is bound to <paramref name="compilationUnit"/>'s
    /// tree and lets the chain-chop layer (spec § 4.4) classify each member-access
    /// link's receiver as a type (link stays inline) or a value (link chops). When the
    /// model is null the chain chopper falls back to the identifier-casing heuristic.
    /// </summary>
    public static Doc Build(
        CompilationUnitSyntax compilationUnit,
        SemanticModel? model)
        => Build(compilationUnit, model, newlinesInInterpolationsAllowed: true);

    /// <summary>
    /// As <see cref="Build(CompilationUnitSyntax, SemanticModel?)"/>, additionally gating
    /// newlines inside non-verbatim interpolation holes: when
    /// <paramref name="newlinesInInterpolationsAllowed"/> is false (the file's project is
    /// below C# 11) <see cref="InterpolatedStringVisitor"/> keeps each hole on one line so
    /// the output does not emit CS8967. When <paramref name="separateImportDirectiveGroups"/>
    /// is true, <see cref="UsingsVisitor"/> inserts a blank line between using-directive
    /// groups whose root namespace segment differs (dotnet_separate_import_directive_groups).
    /// </summary>
    public static Doc Build(
        CompilationUnitSyntax compilationUnit,
        SemanticModel? model,
        bool newlinesInInterpolationsAllowed,
        bool separateImportDirectiveGroups = false)
    {
        using var scope
            = SemanticContext
                .Enter(
                    model,
                    newlinesInInterpolationsAllowed,
                    separateImportDirectiveGroups);

        return Build(
            compilationUnit);
    }

    public static Doc Build(
        CompilationUnitSyntax compilationUnit)
    {
        List<Doc> sections
            = new();

        var doc
            = UsingsVisitor
                .Build(
                    compilationUnit.Usings);

        if (doc is not DocEmpty)
        {
            sections
                .Add(
                    doc);

            if (compilationUnit.AttributeLists.Count > 0
                || compilationUnit.Members.Count > 0)
            {
                sections
                    .Add(
                        new DocLine(
                            LineMode.Hard));
            }
        }

        // File-scoped attributes (`[assembly: ...]`, `[module: ...]`) live on the
        // compilation unit's AttributeLists collection. They render on their own
        // lines between the usings block and the first member.
        if (compilationUnit.AttributeLists.Count > 0)
        {
            sections
                .Add(
                    AttributeVisitor
                        .Build(
                            compilationUnit.AttributeLists,
                            includeFirstListLeadingComment: true));

            if (compilationUnit.Members.Count > 0)
            {
                sections
                    .Add(
                        new DocLine(
                            LineMode.Hard));
            }
        }

        MemberDeclarationSyntax? memberDeclarationSyntax
            = null;

        foreach (var member in compilationUnit
                .Members)
        {
            if (TopLevelBoundaryRequiresBlankLine(
                member,
                memberDeclarationSyntax))
            {
                sections
                    .Add(
                        LayoutConstants.BlankLine());
            }

            sections
                .Add(
                    BuildTopLevelMember(
                        member));

            memberDeclarationSyntax
                = member;
        }

        // A trailing `#pragma` / comment with no newline after it (`#pragma warning
        // restore CS0168` at EOF) lands as leading trivia on the EndOfFileToken — the
        // member loop never sees it. Route it through CommentVisitor so it survives.
        sections
            .Add(
                CommentVisitor
                    .BuildLeading(
                        compilationUnit.EndOfFileToken));

        // Plan 2 / Task 23: final pass collapses any adjacent DocBlankLines to one,
        // implementing spec § 4.8's "max one consecutive blank line" rule.
        return BlankLineNormalizer
            .Normalize(
                new DocConcat(
                    sections));
    }

    /// <summary>
    /// True when a blank line must separate two consecutive compilation-unit members.
    /// Two top-level statements follow the spec § 4.8 statement-separation rule a block
    /// applies, lifted to column 0. The first declaration after a run of top-level
    /// statements gets one, so the entry-point statements are visually divided from the
    /// program's type definitions. A declaration after a declaration (a type, an enum, a
    /// delegate, a block-scoped namespace) gets one, as sibling types inside a namespace
    /// do: without it, a file with no namespace lost the blank line between its types.
    /// </summary>
    private static bool TopLevelBoundaryRequiresBlankLine(
        MemberDeclarationSyntax currentMember,
        MemberDeclarationSyntax? previousMember)
    {
        if (previousMember is null)
        {
            return false;
        }

        if (previousMember is not GlobalStatementSyntax previousGlobalStatement)
        {
            return true;
        }

        if (currentMember is GlobalStatementSyntax currentGlobalStatement)
        {
            return BlockVisitor
                .TopLevelBoundaryRequiresBlankLine(
                    currentGlobalStatement.Statement,
                    previousGlobalStatement.Statement);
        }

        return true;
    }

    private static Doc BuildTopLevelMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseNamespaceDeclarationSyntax ns =>
                NamespaceVisitor
                    .Build(
                        ns),
            DelegateDeclarationSyntax @delegate =>
                DelegateVisitor
                    .Build(
                        @delegate),
            EnumDeclarationSyntax @enum =>
                EnumVisitor
                    .Build(
                        @enum),
            GlobalStatementSyntax globalStatement =>
                GlobalStatementVisitor
                    .Build(
                        globalStatement),
            TypeDeclarationSyntax type =>
                TypeVisitor
                    .Build(
                        type),
            _ =>
                throw new NotImplementedException(
                    $"Top-level member kind {member.GetType().Name} is Plan 3+ scope."),
        };

    /// <summary>Convenience: parse C# source text and build the Doc directly.</summary>
    public static Doc BuildFromSource(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var compilationUnitSyntax
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        return Build(
            Rewrite(
                compilationUnitSyntax));
    }

    /// <summary>
    /// Pre-format rewrites. The optional <paramref name="model"/> selects workspace mode:
    /// when non-null the semantic <see cref="SemanticRewriterPipeline"/> (spec § 6
    /// mega-pass 1) runs first, then the syntactic <see cref="RewriterPipeline.Default"/>;
    /// when null the semantic pipeline is skipped and the § 4.12 semantic rewrites degrade
    /// to warnings (file-only mode).
    /// </summary>
    /// <remarks>
    /// Callers that also run <see cref="Csf.Cli.RoundTripCheck"/> must pass the REWRITTEN
    /// tree to it, not the original — the formatter's output is structurally equivalent
    /// to the rewritten tree, not the original parse.
    /// </remarks>
    public static CompilationUnitSyntax Rewrite(
        CompilationUnitSyntax compilationUnit,
        bool fileScopedNamespacesAllowed = true,
        SemanticModel? model = null,
        bool notPatternAllowed = true,
        bool rawStringLiteralsAllowed = true,
        bool sortSystemDirectivesFirst = true,
        bool switchExpressionAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true)
        => Rewrite(
            compilationUnit: compilationUnit,
            disabledRuleIds: FrozenSet<string>.Empty,
            fileScopedNamespacesAllowed: fileScopedNamespacesAllowed,
            finalModel: out _,
            memberReorderAllowed: true,
            model: model,
            notPatternAllowed: notPatternAllowed,
            rawStringLiteralsAllowed: rawStringLiteralsAllowed,
            sortSystemDirectivesFirst: sortSystemDirectivesFirst,
            switchExpressionAllowed: switchExpressionAllowed,
            targetTypedDefaultAllowed: targetTypedDefaultAllowed,
            targetTypedNewAllowed: targetTypedNewAllowed,
            warnings: out _);

    /// <summary>
    /// As <see cref="Rewrite(CompilationUnitSyntax, SemanticModel?, bool)"/>, additionally
    /// surfacing the non-fatal advisory <paramref name="warnings"/> the semantic
    /// pipeline collected (spec § 4.12) — e.g. a public member a naming rewriter
    /// declined to rename. The list is empty in file-only mode (no semantic pipeline).
    /// <paramref name="fileScopedNamespacesAllowed"/> gates the block→file-scoped
    /// namespace upgrade: false for a file whose project is below C# 10.
    /// <paramref name="memberReorderAllowed"/> gates BOTH member-reorder passes — the
    /// syntactic <c>MemberReorderRewriter</c> (via <see cref="RewriterPipeline.For"/>)
    /// and the semantic newspaper-order pass — off together when the run disabled
    /// <c>csf_reorder_members</c>. It is a RUN-level flag, not the per-file option.
    /// <paramref name="keptMemberOrderTypes"/> names the types whose serialized member order
    /// the loaded workspace can observe (<c>Csf.Workspace.SerializedTypeOrder</c>): the
    /// syntactic member reorder keeps their serialized members in the order written, and each
    /// one the sort would have moved is reported in <paramref name="warnings"/>.
    /// <paramref name="finalModel"/> receives the last <see cref="SemanticModel"/>
    /// produced by any semantic pass; it is bound to the last tree that a semantic
    /// rewriter emitted, which may or may not equal the <paramref name="compilationUnit"/>
    /// the syntactic pipeline returned. Callers may reuse this model for a downstream
    /// step (e.g. the render phase) when
    /// <c>finalModel.SyntaxTree == rewrittenRoot.SyntaxTree</c> — i.e. when the
    /// syntactic pipeline was a no-op and did not produce a new tree. Null when
    /// <paramref name="model"/> is null (file-only mode).
    /// <paramref name="stringValuesOfTheRun"/> gives the string values of every compilation
    /// of the run, for <c>unused_private_member</c> to keep a private member another
    /// project names by reflection; asked for only when that rule needs them.
    /// </summary>
    public static CompilationUnitSyntax Rewrite(
        CompilationUnitSyntax compilationUnit,
        IReadOnlySet<string> disabledRuleIds,
        out SemanticModel? finalModel,
        SemanticModel? model,
        out IReadOnlyList<string> warnings,
        bool codeMovesAllowed = true,
        ConcatMergeLedger? concatMergeLedger = null,
        IReadOnlyList<SemanticModel>? extraTfmModels = null,
        bool fileHasDeadMemberCandidates = true,
        bool fileScopedNamespacesAllowed = true,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes = null,
        bool memberReorderAllowed = true,
        bool notPatternAllowed = true,
        bool projectHasApproximateTfmReferences = false,
        bool rawStringLiteralsAllowed = true,
        bool sortSystemDirectivesFirst = true,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null,
        bool switchExpressionAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true,
        bool workspaceIsFullySound = false)
    {
        var rewriterPipeline
            = RewriterPipeline
                .For(
                    codeMovesAllowed: codeMovesAllowed,
                    disabledRuleIds: disabledRuleIds,
                    fileScopedNamespacesAllowed: fileScopedNamespacesAllowed,
                    keptMemberOrderTypes: keptMemberOrderTypes,
                    memberReorderAllowed: memberReorderAllowed,
                    sortSystemDirectivesFirst: sortSystemDirectivesFirst);

        if (model is null)
        {
            var syntacticOnly
                = rewriterPipeline
                    .Run(
                        compilationUnit);

            warnings
                = KeptMemberOrderNotes(
                    codeMovesAllowed,
                    keptMemberOrderTypes,
                    memberReorderAllowed,
                    syntacticOnly);

            finalModel
                = null;

            return syntacticOnly;
        }

        // IDEMPOTENCY GUARD: split multi-variable declarations BEFORE the semantic
        // pipeline. VarVsExplicitRewriter keys off the syntactic SHAPE of a
        // declaration — how many variables it holds — but SplitVariableDeclarationRewriter,
        // which reshapes it, lives in RewriterPipeline.Default and runs AFTER the
        // semantic pipeline. On raw input the semantic pass sees an un-split
        // `int a = 1, b = 2;` and skips it (one `var` cannot cover two variables); a
        // SECOND format pass — fed the now-split `int a = 1;` / `int b = 2;` — DOES
        // convert them, so format(format(x)) != format(x). Pre-splitting makes the
        // semantic pipeline always observe one variable per declaration. The pass is
        // idempotent, so RewriterPipeline.Default re-running it later is a no-op.
        var tsSplit
            = PerfTimers.Now();

        SplitVariableDeclarationRewriter splitter
            = new();

        var normalizedForSemantics
            = (CompilationUnitSyntax)splitter
                .Visit(
                    compilationUnit);

        // Same comment check as the syntactic pipeline's: no comment dropped or copied.
        CommentConservation
            .Verify(
                compilationUnit,
                normalizedForSemantics,
                [
                    splitter,
                ]);

        PerfTimers
            .Add(
                PerfPhase.Split,
                tsSplit);

        var semanticRewriterPipeline
            = SemanticRewriterPipeline
                .Build(
                    concatMergeLedger: concatMergeLedger,
                    disabledRuleIds: disabledRuleIds,
                    extraTfmModels: extraTfmModels,
                    fileHasDeadMemberCandidates: fileHasDeadMemberCandidates,
                    model: model,
                    notPatternAllowed: notPatternAllowed,
                    projectHasApproximateTfmReferences: projectHasApproximateTfmReferences,
                    rawStringLiteralsAllowed: rawStringLiteralsAllowed,
                    stringValuesOfTheRun: stringValuesOfTheRun,
                    switchExpressionAllowed: switchExpressionAllowed,
                    targetTypedDefaultAllowed: targetTypedDefaultAllowed,
                    targetTypedNewAllowed: targetTypedNewAllowed,
                    workspaceIsFullySound: workspaceIsFullySound);

        var tsSemantic
            = PerfTimers.Now();

        var semanticallyRewritten
            = semanticRewriterPipeline
                .Run(
                    normalizedForSemantics,
                    out var semanticPipelineModel);

        PerfTimers
            .Add(
                PerfPhase.SemanticPipeline,
                tsSemantic);

        warnings
            = semanticRewriterPipeline
                .Warnings;

        // Track the most-recently-bound semantic model through the remaining passes.
        // Each pass that skips its rebind (fast-path) returns null from its out-param,
        // meaning the previous step's model is still the freshest one.
        var semanticModel
            = semanticPipelineModel;

        var tsSyntactic
            = PerfTimers.Now();

        var syntacticallyRewritten
            = rewriterPipeline
                .Run(
                    semanticallyRewritten);

        warnings =
        [
            ..warnings,
            ..KeptMemberOrderNotes(
                codeMovesAllowed,
                keptMemberOrderTypes,
                memberReorderAllowed,
                syntacticallyRewritten),
        ];

        PerfTimers
            .Add(
                PerfPhase.SyntacticPipeline,
                tsSyntactic);

        // IDEMPOTENCY GUARD: settle `var`↔explicit for locals that RewriterPipeline.Default
        // just braced out of a switch section — see RunVarVsExplicitSettlePass. Without
        // this re-pass a switch-section local stays explicit on the first format pass
        // but converts to `var` on the second. Skipped when var_vs_explicit is disabled:
        // the settle pass re-runs VarVsExplicitRewriter, which the main pipeline already
        // omitted, so running it here would re-introduce the very rewrite the user disabled.
        var tsSettle
            = PerfTimers.Now();

        var settledVarVsExplicit
            = VarVsExplicitSettlePassEnabled(
                disabledRuleIds)
                ? SemanticRewriterPipeline
                    .RunVarVsExplicitSettlePass(
                        out var settleModel,
                        model,
                        syntacticallyRewritten)
                : NoSettlePass(
                    syntacticallyRewritten,
                    out settleModel);

        PerfTimers
            .Add(
                PerfPhase.Settle,
                tsSettle);

        if (settleModel is not null)
        {
            semanticModel
                = settleModel;
        }

        // The § 4.7-step-3 newspaper member ordering runs LAST: it refines the
        // methods section after the syntactic MemberReorderRewriter has done the
        // kind-grouping pass, so it is not part of SemanticRewriterPipeline.Build
        // (that pipeline runs ahead of RewriterPipeline.Default). Skipped wholesale
        // when the run disabled member reorder — leaving methods in source order,
        // consistent with the omitted syntactic MemberReorderRewriter above.
        if (!memberReorderAllowed)
        {
            finalModel
                = semanticModel;

            return settledVarVsExplicit;
        }

        var tsNewspaper
            = PerfTimers.Now();

        var newspaperOrdered
            = SemanticRewriterPipeline
                .RunNewspaperOrder(
                    out var newspaperModel,
                    model,
                    settledVarVsExplicit);

        PerfTimers
            .Add(
                PerfPhase.Newspaper,
                tsNewspaper);

        if (newspaperModel is not null)
        {
            semanticModel
                = newspaperModel;
        }

        finalModel
            = semanticModel;

        return newspaperOrdered;
    }

    // The report lines of the serialized types the member reorder left as written, when the
    // member reorder ran at all (it is skipped with member reorder off or code moves disallowed).
    private static IReadOnlyList<string> KeptMemberOrderNotes(
        bool codeMovesAllowed,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes,
        bool memberReorderAllowed,
        SyntaxNode rewritten)
        => memberReorderAllowed
            && codeMovesAllowed
            ? MemberReorderRewriter
                .KeptTypeNotes(
                    rewritten,
                    keptMemberOrderTypes)
            : [];

    private static bool VarVsExplicitSettlePassEnabled(
        IReadOnlySet<string> disabledRuleIds)
        => !disabledRuleIds
            .Contains(
                SemanticRewriterPipeline.VarVsExplicitRuleId);

    // Trivial pass-through used when the settle pass is disabled, so the out-param
    // chain stays uniform.
    private static CompilationUnitSyntax NoSettlePass(
        CompilationUnitSyntax compilationUnit,
        out SemanticModel? finalModel)
    {
        finalModel
            = null;

        return compilationUnit;
    }
}
