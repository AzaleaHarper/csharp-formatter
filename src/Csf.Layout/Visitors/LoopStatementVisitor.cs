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
/// A bare-body loop (e.g. <c>while (x) DoIt();</c>) is braced upstream by
/// <see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/>; the one bare body that
/// survives — one straddling a conditional <c>#if</c>/<c>#else</c>/<c>#endif</c> — is
/// rendered bare by <see cref="EmbeddedStatementDoc"/>. Same handling as
/// <see cref="IfStatementVisitor"/>'s bare-body case.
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
            ForEachVariableStatementSyntax @foreach =>
                ForEachVariableStatementVisitor
                    .Build(
                        @foreach),
            ForStatementSyntax @for => BuildFor(
                @for),
            WhileStatementSyntax @while => BuildWhile(
                @while),
            _ =>
                throw new ArgumentException(
                    $"LoopStatementVisitor does not handle {loop.GetType().Name}",
                    nameof(loop)),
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
                    @do.Statement),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "while "),
                ConditionDoc
                    .Build(
                        @do.OpenParenToken,
                        @do.Condition),
                new DocText(
                    ";"),
            ]);

    private static DocConcat BuildForEach(
        ForEachStatementSyntax @foreach)
    {
        // A wrapping collection expression (a chopping chain, a
        // complex-argument call) chops through the expression visitors —
        // flat-island parity, ruled 2026-08-28: the same chain that chops
        // as a statement stayed flat inside a foreach header (129-col
        // Select/Union headers in the corpus). The closing `)`
        // hugs the last chopped line. Simple collections keep the flat
        // header while it fits.
        if (ExpressionWrapping.Wraps(@foreach.Expression))
        {
            return new DocConcat(
                [
                    new DocText(
                        $"{ForEachHeaderPrefix(
                            @foreach)}"),
                    new DocIndent(
                        1,
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                @foreach.Expression)),
                    new DocText(
                        ")"),
                    BuildBracedBody(
                        @foreach.Statement)
                ]);
        }

        return new DocConcat(
            [
                FlatWhileItFits
                    .Build(
                        @foreach.Expression,
                        new DocConcat(
                            [
                                new DocText(
                                    ForEachHeaderText(
                                        @foreach)[..^1]),
                                CommentVisitor
                                    .OwnedTrailingComment(
                                        @foreach.Expression),
                                new DocText(
                                    ")"),
                            ]),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        ForEachHeaderPrefix(
                                            @foreach)),
                                    new DocIndent(
                                        1,
                                        ExpressionVisitor
                                            .BuildBodyLevelInline(
                                                @foreach.Expression)),
                                    new DocText(
                                        ")")
                                ])),
                BuildBracedBody(
                    @foreach.Statement)
            ]);
    }

    private static string ForEachHeaderPrefix(
        ForEachStatementSyntax @foreach)
    {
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
                .NormalizeSpacing()
                .ToFullString();

        return $"{await}foreach ({type} {@foreach
            .Identifier
            .Text} in ";
    }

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
                .NormalizeSpacing()
                .ToFullString();

        var identifier
            = @foreach
                .Identifier
                .Text;

        var collection
            = NormalizedText
                .SafeNormalizedText(
                    @foreach.Expression);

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
                    @for.Statement),
            ]);

    private static DocConcat BuildForClauses(
        ForStatementSyntax @for)
        // #303 ruling 3 (2026-08-27): the header's internal statements take the
        // SAME layout as their statement forms — the initializer splits at `=`,
        // a compound condition chops per operand — instead of the flat
        // normalized text this emitted before. Only the shapes with a
        // structural owner divert; multi-declarator / multi-initializer /
        // multi-incrementor clauses keep the flat rendering.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                ForInitializerDoc(
                    @for),
                new DocText(
                    ";"),
                new DocLine(
                    LineMode.Hard),
                ForConditionDoc(
                    @for),
                new DocText(
                    ";"),
                new DocLine(
                    LineMode.Hard),
                ForIncrementorDoc(
                    @for),
            ]);

    private static Doc ForInitializerDoc(
        ForStatementSyntax @for)
    {
        // `var i = 0` (or an equivalent trivial atom) keeps the whole clause
        // on one line — ruled 2026-08-27: the header `=` split is for
        // initializers with something to say, not loop counters.
        if (ForInitializerIsTrivial(@for))
        {
            return ForInitializerTextDoc(
                @for);
        }

        // `int i = Compute(n)` — a single-declarator declaration splits at `=`
        // exactly like a local declaration statement.
        if (@for
                .Declaration is
            {
                Variables: [

                    {
                        Initializer: { } initializer
                    } declarator
                ]
            } declaration
            && declarator.ArgumentList is null)
        {
            var headerDeclaration
                = declaration
                    .WithVariables(
                        SyntaxFactory
                            .SingletonSeparatedList(
                                SyntaxFactory
                                    .VariableDeclarator(
                                        declarator.Identifier)));

            return EqualsClauseDoc
                .BuildClause(
                    initializer,
                    "=",
                    new DocText(
                        NormalizedText
                            .SafeNormalizedText(
                                headerDeclaration)
                            .Trim()));
        }

        // `i = 0` — a single expression initializer is an assignment and takes
        // the statement layout (the `=` continuation line).
        if (@for.Declaration is null
            && @for.Initializers is [AssignmentExpressionSyntax assignment])
        {
            return AssignmentVisitor
                .BuildStatement(
                    assignment);
        }

        return ForInitializerTextDoc(
            @for);
    }

    /// <summary>
    /// True when the initializer's value is a trivial atom — a literal, an
    /// identifier, or a signed literal (<c>0</c>, <c>n</c>, <c>-1</c>) — for
    /// either the declaration or the expression-initializer form.
    /// </summary>
    private static bool ForInitializerIsTrivial(
        ForStatementSyntax @for)
    {
        var value
            = @for switch
            {

                {
                    Declaration.Variables: [

                        {
                            Initializer.Value: { } declared
                        }
                    ]
                } => declared,

                {
                    Declaration: null,
                    Initializers: [
                        AssignmentExpressionSyntax assigned
                    ]
                } =>
                    assigned
                        .Right,
                _ => null,
            };

        return value is LiteralExpressionSyntax
            or IdentifierNameSyntax
            or PrefixUnaryExpressionSyntax
            {
                Operand: LiteralExpressionSyntax
            };
    }

    // The initializer as text, with the comment its last value owns, before the `;`.
    private static DocConcat ForInitializerTextDoc(
        ForStatementSyntax @for)
    {
        var lastValue
            = @for
                .Declaration
                ?.Variables
                .LastOrDefault()
                ?.Initializer
                ?.Value
                ?? @for
                    .Initializers
                    .LastOrDefault();

        return new DocConcat(
            [
                new DocText(
                    ForInitializerText(
                        @for)),
                lastValue is null
                    ? DocEmpty.Instance
                    : CommentVisitor
                        .OwnedTrailingCommentOfText(
                            lastValue),
            ]);
    }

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

        return string
            .Join(
                ", ",
                @for
                    .Initializers
                    .Select(
                        ForClauseText));
    }

    private static Doc ForConditionDoc(
        ForStatementSyntax @for)
        => @for
            .Condition is { } condition
            ? ExpressionVisitor
                .BuildBodyLevelInline(
                    condition)
            : DocEmpty.Instance;

    private static Doc ForIncrementorDoc(
        ForStatementSyntax @for)
        => @for
            .Incrementors is [
            { } incrementor
        ]
            ? ExpressionVisitor
                .Build(
                    incrementor)
            : new DocConcat(
                [
                    new DocText(
                        ForIncrementorText(
                            @for)),
                    @for
                        .Incrementors
                        .LastOrDefault() is { } last
                        ? CommentVisitor
                            .OwnedTrailingCommentOfText(
                                last)
                        : DocEmpty.Instance,
                ]);

    private static string ForIncrementorText(
        ForStatementSyntax @for)
        // Comma-joined incrementors (rare multi-incrementor `for`); empty when absent.
        => string
            .Join(
                ", ",
                @for
                    .Incrementors
                    .Select(
                        ForClauseText));

    private static string ForClauseText(
        SyntaxNode? clause)
        => clause is null
            ? ""
            : NormalizedText
                .SafeNormalizedText(
                    clause)
                .Trim();

    private static DocConcat BuildWhile(
        WhileStatementSyntax @while)
        => new DocConcat(
            [
                new DocText(
                    "while "),
                ConditionDoc
                    .Build(
                        @while.OpenParenToken,
                        @while.Condition),
                BuildBracedBody(
                    @while.Statement),
            ]);

    /// <summary>
    /// Renders a loop body — normally a brace-wrapped block. Shared with
    /// <see cref="ForEachVariableStatementVisitor"/>. A bare body survives only when it
    /// straddles a conditional directive; <see cref="EmbeddedStatementDoc"/> renders it.
    /// </summary>
    internal static Doc BuildBracedBody(
        StatementSyntax body)
        => EmbeddedStatementDoc
            .Build(
                body);

    /// <summary>
    /// True for the five loop statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 4.8 blank-line-before-block).
    /// </summary>
    public static bool IsLoop(
        StatementSyntax statement)
        => statement is DoStatementSyntax
            or ForEachStatementSyntax
            or ForEachVariableStatementSyntax
            or ForStatementSyntax
            or WhileStatementSyntax;
}
