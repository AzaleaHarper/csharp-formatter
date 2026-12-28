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
/// Top-level entry: runs the pre-format rewrites over a <see cref="CompilationUnitSyntax"/>
/// and builds the <see cref="Doc"/> the renderer consumes. Throws
/// <see cref="NotImplementedException"/> for a construct no visitor covers.
/// </summary>
public static class CSharpDocBuilder
{
    /// <summary>
    /// Builds the <see cref="Doc"/> for an already-rewritten compilation unit. A non-null
    /// <paramref name="model"/>, bound to the unit's tree, lets the chain chop (spec § 4) tell
    /// a type receiver from a value receiver; without it the identifier-casing heuristic applies.
    /// </summary>
    public static Doc Build(
        CompilationUnitSyntax compilationUnit,
        SemanticModel? model)
        => Build(
            compilationUnit,
            model,
            newlinesInInterpolationsAllowed: true);

    /// <summary>
    /// As <see cref="Build(CompilationUnitSyntax, SemanticModel?)"/>, with the per-file
    /// layout options.
    /// </summary>
    /// <param name="newlinesInInterpolationsAllowed">False below C# 11, where a newline inside
    /// a non-verbatim interpolation hole is CS8967.</param>
    /// <param name="separateImportDirectiveGroups">The
    /// <c>dotnet_separate_import_directive_groups</c> option: a blank line between using
    /// groups whose root namespace differs.</param>
    public static Doc Build(
        CompilationUnitSyntax compilationUnit,
        SemanticModel? model,
        bool newlinesInInterpolationsAllowed,
        bool separateImportDirectiveGroups = false)
    {
        using var scope
            = SemanticContext.Enter(
                model,
                newlinesInInterpolationsAllowed,
                separateImportDirectiveGroups);

        return Build(compilationUnit);
    }

    public static Doc Build(
        CompilationUnitSyntax compilationUnit)
    {
        List<Doc> sections
            = new();

        var doc
            = UsingsVisitor.Build(
                compilationUnit.Externs,
                compilationUnit.Usings);

        if (doc is not DocEmpty)
        {
            sections.Add(doc);

            if (compilationUnit
                .AttributeLists
                .Count
                > 0
                || compilationUnit
                    .Members
                    .Count
                    > 0)
            {
                sections.Add(DocLine.Hard);
            }
        }

        if (compilationUnit
            .AttributeLists
            .Count
            > 0)
        {
            sections.Add(
                AttributeVisitor.Build(
                    compilationUnit.AttributeLists,
                    includeFirstListLeadingComment: true));

            if (compilationUnit
                .Members
                .Count
                > 0)
            {
                sections.Add(DocLine.Hard);
            }
        }

        MemberDeclarationSyntax? previousMember
            = null;

        // A top-level statement is laid out once: the blank-line rule reads the previous
        // statement's layout and the same Doc goes into the output, so a nest of lambdas
        // inside it is built once, not once per reader.
        Doc? previousStatementDoc
            = null;

        foreach (var member in compilationUnit.Members)
        {
            var statementDoc
                = member is GlobalStatementSyntax globalStatement
                ? BlockVisitor.BuildTopLevelStatement(globalStatement.Statement)
                : null;

            if (TopLevelBoundaryRequiresBlankLine(
                member,
                previousMember,
                previousStatementDoc))
            {
                sections.Add(LayoutConstants.BlankLine());
            }

            sections.Add(
                statementDoc is null
                    ? BuildTopLevelMember(member)
                    : GlobalStatementVisitor.Build(statementDoc));

            previousMember
                = member;

            previousStatementDoc
                = statementDoc;
        }

        // A trailing `#pragma` or comment at end of file is leading trivia of the
        // EndOfFileToken, which the member loop never sees.
        sections.Add(
            CommentVisitor.BuildLeading(compilationUnit.EndOfFileToken));

        return BlankLineNormalizer.Normalize(
            new DocConcat(sections));
    }

    // Two top-level statements follow the block statement rule (spec § 8) lifted to
    // column 0; a declaration gets a blank line after anything, as sibling types inside
    // a namespace do.
    private static bool TopLevelBoundaryRequiresBlankLine(
        MemberDeclarationSyntax currentMember,
        MemberDeclarationSyntax? previousMember,
        Doc? previousStatementDoc)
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
            return BlockVisitor.TopLevelBoundaryRequiresBlankLine(
                currentGlobalStatement.Statement,
                previousGlobalStatement.Statement,
                previousStatementDoc!);
        }

        return true;
    }

    private static Doc BuildTopLevelMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseNamespaceDeclarationSyntax ns => NamespaceVisitor.Build(ns),
            DelegateDeclarationSyntax @delegate => DelegateVisitor.Build(
                @delegate),
            EnumDeclarationSyntax @enum => EnumVisitor.Build(@enum),
            TypeDeclarationSyntax type => TypeVisitor.Build(type),
            _ => TypeVisitor.BuildMember(member),
        };

    /// <summary>
    /// The text of an expression in a view's text or attribute: one line, as in the hole of an
    /// interpolated string.
    /// </summary>
    public static Doc BuildFlatInView(
        ExpressionSyntax expression,
        IReadOnlySet<string> valueNames)
    {
        using var viewScope
            = SemanticContext.EnterView(valueNames);

        return InterpolatedStringVisitor.BuildFlat(expression);
    }

    /// <summary>Parses C# source and builds its <see cref="Doc"/>, rewrites included.</summary>
    public static Doc BuildFromSource(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(source);

        var compilationUnitSyntax
            = (CompilationUnitSyntax)syntaxTree.GetRoot();

        return Build(
            Rewrite(compilationUnitSyntax));
    }

    /// <summary>
    /// Builds the <see cref="Doc"/> of a whole unit of a view's C#, without a model:
    /// <paramref name="valueNames"/> are the names that are values there, however they are
    /// capitalised.
    /// </summary>
    public static Doc BuildInView(
        CompilationUnitSyntax compilationUnit,
        IReadOnlySet<string> valueNames)
    {
        using var scope
            = SemanticContext.Enter(model: null);

        using var viewScope
            = SemanticContext.EnterView(valueNames);

        return Build(compilationUnit);
    }

    /// <summary>
    /// As <see cref="BuildInView(CompilationUnitSyntax, IReadOnlySet{string})"/>, for one
    /// expression or one statement of the unit, to be written behind a view's <c>@</c>.
    /// </summary>
    public static Doc BuildInView(
        SyntaxNode expressionOrStatement,
        IReadOnlySet<string> valueNames)
    {
        using var scope
            = SemanticContext.Enter(model: null);

        using var viewScope
            = SemanticContext.EnterView(valueNames);

        return expressionOrStatement switch
        {
            ExpressionSyntax expression => ExpressionVisitor.BuildReturnValue(
                expression),
            StatementSyntax statement => BlockVisitor.BuildTopLevelStatement(
                statement),
            _ => throw new NotImplementedException(
                $"no piece of a view: {expressionOrStatement.Kind()}"),
        };
    }

    /// <summary>
    /// Runs the pre-format rewrites: with a <paramref name="model"/>, the
    /// <see cref="SemanticRewriterPipeline"/> first and then the syntactic
    /// <see cref="RewriterPipeline"/>; with none, only the syntactic ones.
    /// </summary>
    /// <remarks>
    /// A round-trip check must compare against the rewritten tree, not the original parse:
    /// the formatter's output is structurally equivalent only to the former.
    /// </remarks>
    public static CompilationUnitSyntax Rewrite(
        CompilationUnitSyntax compilationUnit,
        bool collectionExpressionsAllowed = true,
        bool fileScopedNamespacesAllowed = true,
        SemanticModel? model = null,
        bool notPatternAllowed = true,
        bool rawStringLiteralsAllowed = true,
        bool sortSystemDirectivesFirst = true,
        bool switchExpressionAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true,
        bool typePatternsAllowed = true)
        => Rewrite(
            collectionExpressionsAllowed: collectionExpressionsAllowed,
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
            typePatternsAllowed: typePatternsAllowed,
            warnings: out _);

    /// <summary>
    /// Runs the pre-format rewrites with every run-level option and surfaces the advisory
    /// warnings the semantic pipeline collected (spec § 12).
    /// </summary>
    /// <param name="finalModel">The model bound to the last tree a semantic pass emitted, or
    /// null in file-only mode. It describes the returned tree only when the syntactic
    /// pipeline changed nothing (<c>finalModel.SyntaxTree == result.SyntaxTree</c>).</param>
    /// <param name="warnings">Empty in file-only mode.</param>
    /// <param name="collectionExpressionsAllowed">False below C# 12.</param>
    /// <param name="fileScopedNamespacesAllowed">False below C# 10.</param>
    /// <param name="typePatternsAllowed">False below C# 9.</param>
    /// <param name="memberReorderAllowed">A run-level flag, not the per-file option: it turns
    /// off both the syntactic member reorder and the semantic newspaper order together.</param>
    /// <param name="stringValuesOfTheRun">The string literal values of every compilation of
    /// the run, so <c>unused_private_member</c> keeps a member another project names by
    /// reflection; called only when that rule needs them.</param>
    public static CompilationUnitSyntax Rewrite(
        CompilationUnitSyntax compilationUnit,
        IReadOnlySet<string> disabledRuleIds,
        out SemanticModel? finalModel,
        SemanticModel? model,
        out IReadOnlyList<string> warnings,
        bool codeMovesAllowed = true,
        bool collectionExpressionsAllowed = true,
        ConcatMergeLedger? concatMergeLedger = null,
        IReadOnlyList<SemanticModel>? extraTfmModels = null,
        bool fileHasDeadMemberCandidates = true,
        bool fileScopedNamespacesAllowed = true,
        bool memberReorderAllowed = true,
        bool notPatternAllowed = true,
        bool projectHasApproximateTfmReferences = false,
        bool rawStringLiteralsAllowed = true,
        bool sortSystemDirectivesFirst = true,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null,
        bool switchExpressionAllowed = true,
        bool targetTypedDefaultAllowed = true,
        bool targetTypedNewAllowed = true,
        bool typePatternsAllowed = true,
        bool workspaceIsFullySound = false)
    {
        var rewriterPipeline
            = RewriterPipeline.For(
                fileScopedNamespacesAllowed,
                codeMovesAllowed: codeMovesAllowed,
                collectionExpressionsAllowed: collectionExpressionsAllowed,
                disabledRuleIds: disabledRuleIds,
                memberReorderAllowed: memberReorderAllowed,
                sortSystemDirectivesFirst: sortSystemDirectivesFirst,
                typePatternsAllowed: typePatternsAllowed);

        if (model is null)
        {
            warnings
                = [];

            finalModel
                = null;

            return InTheInputsTree(
                compilationUnit,
                rewriterPipeline.Run(compilationUnit));
        }

        // Idempotency: VarVsExplicitRewriter skips a multi-variable declaration, and the
        // syntactic pipeline splits those only after the semantic pipeline has run, so
        // without this pre-split a second format would convert what the first left alone.
        var tsSplit
            = PerfTimers.Now();

        SplitVariableDeclarationRewriter splitter
            = new();

        var normalizedForSemantics
            = (CompilationUnitSyntax)CommentConservation.Rewrite(
                splitter,
                compilationUnit);

        CommentConservation.Verify(
            compilationUnit,
            normalizedForSemantics,
            [
                splitter,
            ]);

        PerfTimers.Add(
            PerfPhase.Split,
            tsSplit);

        var semanticRewriterPipeline
            = SemanticRewriterPipeline.Build(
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
            = semanticRewriterPipeline.Run(
                normalizedForSemantics,
                out var semanticPipelineModel);

        PerfTimers.Add(
            PerfPhase.SemanticPipeline,
            tsSemantic);

        warnings
            = semanticRewriterPipeline.Warnings;

        var semanticModel
            = semanticPipelineModel;

        var tsSyntactic
            = PerfTimers.Now();

        var syntacticallyRewritten
            = rewriterPipeline.Run(semanticallyRewritten);

        PerfTimers.Add(
            PerfPhase.SyntacticPipeline,
            tsSyntactic);

        // Idempotency: a local the syntactic pipeline just braced out of a switch section
        // would otherwise convert to `var` only on the second format. Skipped when
        // var_vs_explicit is disabled, or the settle pass would reintroduce that rewrite.
        var tsSettle
            = PerfTimers.Now();

        var settledVarVsExplicit
            = VarVsExplicitSettlePassEnabled(disabledRuleIds)
            ? SemanticRewriterPipeline.RunVarVsExplicitSettlePass(
                out var settleModel,
                model,
                syntacticallyRewritten)
            : NoSettlePass(
                syntacticallyRewritten,
                out settleModel);

        PerfTimers.Add(
            PerfPhase.Settle,
            tsSettle);

        if (settleModel is not null)
        {
            semanticModel
                = settleModel;
        }

        // The newspaper order (spec § 7, step 3) refines the methods group the syntactic
        // MemberReorderRewriter has just formed, so it cannot run inside the semantic
        // pipeline, which precedes the syntactic one.
        if (!memberReorderAllowed)
        {
            finalModel
                = semanticModel;

            return InTheInputsTree(
                compilationUnit,
                settledVarVsExplicit);
        }

        var tsNewspaper
            = PerfTimers.Now();

        var newspaperOrdered
            = SemanticRewriterPipeline.RunNewspaperOrder(
                out var newspaperModel,
                model,
                settledVarVsExplicit);

        PerfTimers.Add(
            PerfPhase.Newspaper,
            tsNewspaper);

        if (newspaperModel is not null)
        {
            semanticModel
                = newspaperModel;
        }

        finalModel
            = semanticModel;

        return InTheInputsTree(
            compilationUnit,
            newspaperOrdered);
    }

    // A rewriter that returns a new root leaves it in a tree with no path, by which the
    // workspace finds the file's compilation: the chain layout's model would then bind
    // against the BCL and the SDK's implicit usings and read the project's own types by
    // their casing (spec § 4).
    // The same root comes back when its tree already carries the input's path and options,
    // so a model bound to the last tree a pass emitted still describes the result.
    private static CompilationUnitSyntax InTheInputsTree(
        CompilationUnitSyntax compilationUnit,
        CompilationUnitSyntax rewritten)
        => TreeOrigin.Restore(
            compilationUnit.SyntaxTree,
            rewritten);

    private static bool VarVsExplicitSettlePassEnabled(
        IReadOnlySet<string> disabledRuleIds)
        => !disabledRuleIds.Contains(
            SemanticRewriterPipeline.VarVsExplicitRuleId);

    private static CompilationUnitSyntax NoSettlePass(
        CompilationUnitSyntax compilationUnit,
        out SemanticModel? finalModel)
    {
        finalModel
            = null;

        return compilationUnit;
    }
}
