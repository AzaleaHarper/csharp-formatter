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
/// A <c>for</c> header chops into its three clauses — initializer, condition,
/// incrementor — each on its own line at +1 indent (Plan 4 Task 24e rule 2). A
/// <c>foreach</c> header renders inline via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>. <c>while</c> and
/// <c>do…while</c> route their condition through <see cref="ConditionDoc"/> and chop
/// compound <c>&amp;&amp;</c>/<c>||</c>.
/// </para>
/// </remarks>
internal static class LoopStatementVisitor
{
    public static Doc Build(
        StatementSyntax loop)
        => loop switch
        {
            DoStatementSyntax @do => BuildDo(
                @do),
            ForEachStatementSyntax @foreach => BuildForEach(
                @foreach),
            ForEachVariableStatementSyntax @foreach => ForEachVariableStatementVisitor.Build(
                @foreach),
            ForStatementSyntax @for => BuildFor(
                @for),
            WhileStatementSyntax @while => BuildWhile(
                @while),
            _ => throw new ArgumentException($"LoopStatementVisitor does not handle {loop.GetType().Name}", nameof(loop)),
        };

    private static DocConcat BuildDo(
        DoStatementSyntax @do)
        // Spec § 4.5: `do { body } while (cond);` — the `while (cond);` clause sits on
        // its own line below the closing brace at the same indent as `do`.
        => new DocConcat(
            [
                new DocText(
                    "do"),
                BuildBracedBody(
                    @do
                        .Statement),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "while "),
                ConditionDoc.Build(
                    @do
                        .Condition),
                new DocText(
                    ";"),]);

    private static DocConcat BuildForEach(
        ForEachStatementSyntax @foreach)
        => new DocConcat(
            [
                new DocText(
                    ForEachHeaderText(
                        @foreach)),
                BuildBracedBody(
                    @foreach
                        .Statement)]);

    private static string ForEachHeaderText(
        ForEachStatementSyntax @foreach)
    {
        // Build the `foreach (Type id in collection)` header from the statement's
        // component nodes rather than NormalizeWhitespace-ing the whole statement and
        // string-scanning for the body's `{`. The latter is unsound: an interpolated
        // string in the collection expression (`$"*{ext}"`) contains its own `{`, so
        // the scan would truncate the header mid-string. Each component is normalized
        // and trivia-stripped individually so embedded whitespace tightens to
        // canonical form (matching ForEachVariableStatementVisitor).
        var await
            = @foreach
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
                ? """await """
                : "";

        var type
            = @foreach
                .Type
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString();

        var identifier
            = @foreach
                .Identifier
                .Text;

        var collection
            = @foreach
                .Expression
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString();

        return $"{await}foreach ({type} {identifier} in {collection})";
    }

    private static DocConcat BuildFor(
        ForStatementSyntax @for)
        // Plan 4 Task 24e rule 2: a `for` header's three clauses each render on
        // their own line — `for (` then the initializer, condition, and
        // incrementor clauses at +1, the close paren glued to the incrementor.
        => new DocConcat(
            [
                new DocText(
                    "for ("),
                new DocIndent(
                    1,
                    BuildForClauses(
                        @for)),
                new DocText(
                    ")"),
                BuildBracedBody(
                    @for
                        .Statement),]);

    private static DocConcat BuildForClauses(
        ForStatementSyntax @for)
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    $"{ForInitializerText(
                        @for)};"),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    $"{ForClauseText(
                        @for
                            .Condition)};"),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    ForIncrementorText(
                        @for)),]);

    private static string ForInitializerText(
        ForStatementSyntax @for)
    {
        // The initializer is either a declaration (`int i = 0`) or a comma-separated
        // list of expressions (`i = 0, j = n`); both render inline as one clause.
        if (@for
                .Declaration is { } declaration)
        {
            return ForClauseText(
                declaration);
        }

        return string.Join(
            ", ",
            @for
                .Initializers
                .Select(
                    ForClauseText));
    }

    private static string ForClauseText(
        SyntaxNode? clause)
        => clause is null
            ? ""
            : clause
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();

    private static string ForIncrementorText(
        ForStatementSyntax @for)
        // Comma-joined incrementors (rare multi-incrementor `for`); empty when absent.
        => string.Join(", ", @for.Incrementors.Select(ForClauseText));

    private static DocConcat BuildWhile(
        WhileStatementSyntax @while)
        => new DocConcat(
            [
                new DocText(
                    "while "),
                ConditionDoc.Build(
                    @while
                        .Condition),
                BuildBracedBody(
                    @while
                        .Statement),]);

    /// <summary>
    /// Renders a loop body — a brace-wrapped block. Shared with
    /// <see cref="ForEachVariableStatementVisitor"/>. Bare-body loops are a syntax
    /// rewrite (see the remarks on this type) and throw here.
    /// </summary>
    internal static Doc BuildBracedBody(
        StatementSyntax body)
    {
        if (body is not BlockSyntax block)
        {
            throw new NotImplementedException(
                $"bare-body loops (e.g. `while (x) DoIt();`) require a syntax rewrite to add braces per spec § 4.5; the rewriter is Plan 3 scope");
        }

        return BlockVisitor.Build(
            block);
    }

    /// <summary>
    /// True for the five loop statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 4.8 blank-line-before-block).
    /// </summary>
    public static bool IsLoop(
        StatementSyntax statement)
        => statement is DoStatementSyntax or ForEachStatementSyntax or ForEachVariableStatementSyntax or ForStatementSyntax or WhileStatementSyntax;
}
