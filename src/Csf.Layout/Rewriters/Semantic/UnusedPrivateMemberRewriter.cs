using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a <c>private</c> field the COMPILER itself proves unused across the whole
/// project compilation — a field flagged <c>CS0169</c> ("the field is never used") is a
/// pure declaration delete (no read, no write, so no assignment to clean up). This is
/// csf's first <see cref="RuleScope.CrossFile"/> rule: <c>CS0169</c> is computed over the
/// ENTIRE compilation — hand-written siblings AND the SDK-pre-emitted generated trees
/// folded in by #150 — so a private field used only by a generated partial (MVVM
/// <c>[ObservableProperty]</c>, <c>[GeneratedRegex]</c>, …) is seen as used and KEPT.
/// </summary>
/// <remarks>
/// <para>
/// THE MOST DANGEROUS RULE IN THE SYSTEM. csf's per-project compilation is BEST-EFFORT,
/// not guaranteed complete, and a removal acting on ABSENCE of usage deletes live code the
/// moment a usage is unseen (unloaded project, unresolved reference, reflection, inactive
/// <c>#if</c>). Every gate in the safety floor exists to convert "looks unused" into
/// POSITIVE proof of non-usage on a complete picture, and to bail otherwise:
/// </para>
/// <list type="number">
/// <item>Workspace fully sound — the <c>workspaceFullySound</c> ctor flag (threaded from
/// <c>Csf.Cli.FormatRunner</c>, which reads
/// <c>Csf.Workspace.SemanticModelProvider.CurrentWorkspaceIsFullySound</c>; Csf.Layout does
/// not depend on Csf.Workspace, so the soundness fact arrives the same way the
/// language-version gate flags do). A Degraded/Failed workspace — and single-file mode,
/// where the flag defaults <c>false</c> — skips removal entirely (an unloaded project could
/// reference the field).</item>
/// <item>File binds clean — the <c>HasErrors</c> floor, exactly as
/// <see cref="UnusedUsingRewriter"/>: any error-severity diagnostic means csf's view of the
/// file diverges from the real build, so its <c>CS0169</c> verdict cannot be trusted.</item>
/// <item>Positive non-usage — the compiler's own <c>CS0169</c>, never a hand-rolled "I
/// didn't find a use".</item>
/// <item>Conservative attribute guard — keep a field bearing any known
/// reflection/serialization/DI/test attribute, any UNKNOWN/custom attribute, or whose
/// containing type carries a type-level serialization marker.</item>
/// <item>Disabled-<c>#if</c> guard — reuse <see cref="DisabledTextGuard"/>: a field whose
/// name appears as a whole word in inactive <c>#if</c> text is kept.</item>
/// <item>Structural exclusions — only a <c>private</c> field declarator is removed.</item>
/// </list>
/// <para>
/// Unlike the sibling semantic rewriters that visit-then-keep, this pass DECIDES and REMOVES
/// on the ORIGINAL node: the model is bound to the pre-pass tree, so its <c>CS0169</c> spans
/// only line up with the original declarators, and a field has nothing inner for a later pass
/// to rewrite (this is the last field-touching pass). There is therefore no
/// <c>base.VisitFieldDeclaration</c> call — the survivors are rebuilt straight from the
/// original declarators.
/// </para>
/// <para>
/// Slice 1 scope: <c>CS0169</c> fields only (pure declaration delete). <c>CS0414</c>
/// assigned-but-unread fields land in Slice 2, private methods in Slice 3. The rule ships
/// OFF by default (opt in via <c>csf_rule_unused_private_member = true</c>) until the
/// validation gate is green.
/// </para>
/// </remarks>
internal sealed class UnusedPrivateMemberRewriter
    : CSharpSyntaxRewriter
{
    private DisabledTextGuard _disabledTextGuard
        = DisabledTextGuard.None;

    private readonly bool _isWorkspaceFullySound;

    private readonly SemanticModel _model;

    // The declarator-name spans the compiler flagged CS0169 on, IN THIS FILE'S TREE. Empty
    // until the compilation unit is visited; null-checked nowhere because the empty set
    // simply removes nothing.
    private HashSet<TextSpan> _unusedFieldNameSpans
        = [];

    public UnusedPrivateMemberRewriter(
        SemanticModel model,
        bool workspaceFullySound)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;

        _isWorkspaceFullySound
            = workspaceFullySound;
    }

    // The original field rebuilt with the dead declarators removed and the rest untouched.
    // SeparatedList re-derives the comma separators for the surviving variables.
    private static FieldDeclarationSyntax FieldWithOnlySurvivors(
        IReadOnlyCollection<VariableDeclaratorSyntax> deadDeclarators,
        FieldDeclarationSyntax node)
    {
        var survivors
            = node
                .Declaration
                .Variables
                .Where(variable => !deadDeclarators.Contains(variable));

        return node
            .WithDeclaration(
                node
                    .Declaration
                    .WithVariables(
                        SeparatedList(
                            survivors)));
    }

    private bool IsCs0169InThisTree(
        Diagnostic diagnostic)
        => diagnostic.Id == "CS0169"
            && diagnostic.Location.SourceTree == _model.SyntaxTree;

    // A declarator is removable when the compiler flagged its name CS0169 AND the field
    // clears every per-member floor gate: a private removable SHAPE, not attribute-protected,
    // and its name is not referenced from inactive #if text this pass cannot see.
    private bool IsRemovableDeadDeclarator(
        VariableDeclaratorSyntax declarator)
    {
        if (!_unusedFieldNameSpans
            .Contains(
                declarator
                    .Identifier
                    .Span))
        {
            return false;
        }

        if (_model
                .GetDeclaredSymbol(
                    declarator) is not { } fieldSymbol)
        {
            return false;
        }

        if (!UnusedMemberSafety.IsRemovableShape(
            fieldSymbol,
            _model))
        {
            return false;
        }

        if (UnusedMemberSafety.IsProtectedByAttribute(fieldSymbol))
        {
            return false;
        }

        return !_disabledTextGuard
            .MightReference(
                declarator
                    .Identifier
                    .ValueText);
    }

    // Floor gates 1 (workspace sound) + 2 (file binds clean). Either failing vetoes all
    // removal in the file. The attribute guard carries the type-level serialization marker,
    // so a serializer-driven type is handled per-field, not here.
    private bool IsRemovalUnsafeForFile()
        => !_isWorkspaceFullySound || UnusedMemberSafety.HasErrors(_model);

    // The declarator-name spans CS0169 flagged in THIS file's tree. CS0169 is a
    // WHOLE-COMPILATION diagnostic (Compilation.GetDiagnostics, not the per-tree
    // SemanticModel.GetDiagnostics) — so a field used only by a sibling or #150 generated
    // tree is NOT flagged and is kept. Filtered to this model's tree so the rewriter only
    // removes fields declared in the file it is rewriting.
    private HashSet<TextSpan> UnusedFieldNameSpansInThisTree()
        => _model
            .Compilation
            .GetDiagnostics()
            .Where(
                IsCs0169InThisTree)
            .Select(
                diagnostic =>
                    diagnostic
                        .Location
                        .SourceSpan)
            .ToHashSet();

    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (node is not CompilationUnitSyntax compilationUnit)
        {
            return base
                .Visit(
                    node);
        }

        // Floor gates 1 + 2, evaluated once for the whole file: a non-sound workspace or any
        // error-severity diagnostic vetoes EVERY removal in the file. Skip the traversal
        // entirely — there is nothing to remove and the per-field work would be pure overhead.
        if (IsRemovalUnsafeForFile())
        {
            return node;
        }

        _unusedFieldNameSpans
            = UnusedFieldNameSpansInThisTree();

        if (_unusedFieldNameSpans.Count == 0)
        {
            return node;
        }

        _disabledTextGuard
            = DisabledTextGuard.ForNode(
                compilationUnit);

        return base
            .Visit(
                node);
    }

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
    {
        // Decide on the ORIGINAL node (its spans are the ones CS0169 was reported against and
        // the model is bound to). A field has nothing inner for a sibling pass to rewrite in
        // this slice, so visiting it first is unnecessary — but keep the survivors from the
        // original declarators directly.
        var deadDeclarators
            = node
                .Declaration
                .Variables
                .Where(
                    IsRemovableDeadDeclarator)
                .ToList();

        if (deadDeclarators.Count == 0)
        {
            return node;
        }

        if (deadDeclarators.Count == node.Declaration.Variables.Count)
        {
            // Every declarator is dead → drop the whole field (its own leading doc-comment
            // and blank lines go with it). Returning null removes the node from its parent's
            // member list; the renderer collapses any resulting spacing.
            return null;
        }

        // Some-but-not-all declarators dead → keep the field, drop only the dead ones. In
        // production this branch is unreachable: SplitVariableDeclarationRewriter runs in
        // CSharpDocBuilder.Rewrite BEFORE the semantic pipeline, so this rewriter only ever
        // sees single-declarator fields. The partial-survivor path is defensive, exercised by
        // the direct-rewriter unit test.
        return FieldWithOnlySurvivors(
            deadDeclarators,
            node);
    }
}
