using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the four loop statement kinds: <c>for</c>, <c>foreach</c>,
/// <c>while</c>, <c>do…while</c>. Spec § 4.3 (compound <c>&amp;&amp;</c>/<c>||</c> in
/// <c>while</c>/<c>do</c> conditions chop_always — shared with
/// <see cref="IfStatementVisitor"/> via <see cref="ConditionDoc"/>), § 4.5 (Allman
/// braces around all loop bodies; <c>do…while</c> puts the trailing
/// <c>while (cond);</c> on its own line below the closing brace), § 4.8 (blank line
/// before block statements — the boundary predicate lives in
/// <see cref="BlockVisitor"/>, not here).
/// </summary>
/// <remarks>
/// A bare-body loop (e.g. <c>while (x) DoIt();</c>) is a SYNTAX rewrite — adding
/// braces changes the syntax tree and breaks the spec § 8 round-trip equivalence
/// check. Plan 2 throws on bare-body loops; the Plan 3 rewriter will convert them to
/// <c>{ stmt; }</c> upstream of layout. Same precedent as
/// <see cref="IfStatementVisitor"/>'s bare-body handling.
/// <para>
/// For <c>for</c> and <c>foreach</c> headers, Plan 2 renders the entire clause inline
/// via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>; tri-clause layout for
/// pathologically long fors is Phase D scope. Compound <c>&amp;&amp;</c>/<c>||</c>
/// inside a <c>for</c> condition is therefore NOT chopped — it rides the inline
/// header. <c>while</c> and <c>do…while</c> route their condition through
/// <see cref="ConditionDoc"/> and DO chop.
/// </para>
/// </remarks>
internal static class LoopStatementVisitor
{
    public static Doc Build(StatementSyntax loop) => loop switch
    {
        DoStatementSyntax @do => BuildDo(@do),
        ForEachStatementSyntax @foreach => BuildForEach(@foreach),
        ForEachVariableStatementSyntax @foreach => ForEachVariableStatementVisitor.Build(@foreach),
        ForStatementSyntax @for => BuildFor(@for),
        WhileStatementSyntax @while => BuildWhile(@while),
        _ => throw new ArgumentException(
            $"LoopStatementVisitor does not handle {loop.GetType().Name}", nameof(loop)),
    };

    /// <summary>
    /// True for the five loop statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 4.8 blank-line-before-block).
    /// </summary>
    public static bool IsLoop(StatementSyntax statement)
        => statement is DoStatementSyntax
            or ForEachStatementSyntax
            or ForEachVariableStatementSyntax
            or ForStatementSyntax
            or WhileStatementSyntax;

    /// <summary>
    /// Renders a loop body — a brace-wrapped block. Shared with
    /// <see cref="ForEachVariableStatementVisitor"/>. Bare-body loops are a syntax
    /// rewrite (see the remarks on this type) and throw here.
    /// </summary>
    internal static Doc BuildBracedBody(StatementSyntax body)
    {
        if (body is not BlockSyntax block)
        {
            throw new NotImplementedException(
                "bare-body loops (e.g. `while (x) DoIt();`) require a syntax rewrite "
                + "to add braces per spec § 4.5; the rewriter is Plan 3 scope");
        }
        return BlockVisitor.Build(block);
    }

    private static DocConcat BuildDo(DoStatementSyntax @do)
        // Spec § 4.5: `do { body } while (cond);` — the `while (cond);` clause sits on
        // its own line below the closing brace at the same indent as `do`.
        => new DocConcat(
            [
                new DocText("do"),
                BuildBracedBody(@do.Statement),
                new DocLine(LineMode.Hard),
                new DocText("while "),
                ConditionDoc.Build(@do.Condition),
                new DocText(";"),
            ]);

    private static DocConcat BuildFor(ForStatementSyntax @for)
        // Plan 2: render the entire `for (...)` clause inline via NormalizeWhitespace.
        // Tri-clause layout for very long fors is Phase D scope.
        => new DocConcat([new DocText(HeaderText(@for)), BuildBracedBody(@for.Statement)]);

    private static DocConcat BuildForEach(ForEachStatementSyntax @foreach)
        // Plan 2: render the entire `foreach (...)` clause inline via NormalizeWhitespace.
        => new DocConcat([new DocText(HeaderText(@foreach)), BuildBracedBody(@foreach.Statement)]);

    private static DocConcat BuildWhile(WhileStatementSyntax @while)
        => new DocConcat(
            [
                new DocText("while "),
                ConditionDoc.Build(@while.Condition),
                BuildBracedBody(@while.Statement),
            ]);

    private static string HeaderText(StatementSyntax loop)
    {
        // Strip the body AND any surrounding trivia, then NormalizeWhitespace the
        // header. Trivia stripping is essential — otherwise the loop's leading-trivia
        // comments leak through NormalizeWhitespace into the header text, and
        // BlockVisitor's own leading-trivia emission renders them a second time.
        var blockSyntax = SyntaxFactory.Block();
        var statementSyntax = loop switch
        {
            ForEachStatementSyntax @foreach => (StatementSyntax)@foreach.WithStatement(blockSyntax),
            ForStatementSyntax @for => @for.WithStatement(blockSyntax),
            _ => throw new ArgumentException(
                $"HeaderText does not handle {loop.GetType().Name}", nameof(loop)),
        };
        var fullText = statementSyntax.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
        // The result is "for (...) {\n}" or "foreach (...) {\n}"; trim everything from
        // the first `{` onward to leave just the header.
        var braceIndex = fullText.IndexOf('{');
        return fullText[..braceIndex].TrimEnd();
    }
}
