using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an argument list — both <see cref="ArgumentListSyntax"/>
/// (invocations, ctors, <c>this(...)</c>, <c>base(...)</c>) and
/// <see cref="AttributeArgumentListSyntax"/> (attribute usages). Spec § 4.3
/// (chop_always when ≥ 1 argument; empty <c>()</c> stays inline). May 9 spec
/// lock-in: the AttributeArgumentList path applies the SAME chop_always rule,
/// so attribute usages with arguments now chop instead of staying inline.
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. The two argument-list kinds share a single chopper that
/// takes a pre-rendered list of argument <see cref="Doc"/>s and emits them
/// chopped at +1 indent, comma-separated, with the closing <c>)</c> at the end
/// of the last argument's line (not on its own line). C# disallows trailing
/// commas in argument lists, so the spec's trailing-comma rule (§ line 146)
/// does not apply here — same as <see cref="ParameterListVisitor"/>.
///
/// Argument expressions render via <see cref="ExpressionVisitor.Build"/> so
/// nested invocations, lambdas, ternaries etc. all flow through the dispatcher
/// and produce kind-specific layout. The <c>name:</c> / <c>name =</c> / ref-kind
/// prefix is built as a literal text node — none of those tokens have spec
/// layout of their own.
/// </remarks>
internal static class ArgumentListVisitor
{
    public static Doc Build(
        ArgumentListSyntax argumentList)
        => Build(argumentList, linePrefix: "");

    /// <summary>
    /// Renders an argument list, prefixing each chopped argument's line with
    /// <paramref name="linePrefix"/> literal text. A chain segment passes the
    /// chain-dot outdent text so a wrapped argument sits a full +1 indent (4 spaces)
    /// past the <c>.Method(</c> it belongs to — Plan 4 Task 24i. An empty prefix
    /// keeps the standard +1-indent chop used everywhere else.
    /// </summary>
    public static Doc Build(
        ArgumentListSyntax argumentList,
        string linePrefix)
    {
        if (argumentList.Arguments.Count == 0)
        {
            return new DocText(
                "()");
        }

        if (IsSingleInlineLambdaArgument(argumentList))
        {
            return BuildInlineSingleArgument(
                argumentList
                    .Arguments[0]);
        }

        // Inside an interpolation hole that must stay on one line (a hole below C# 11),
        // the chop_always rule would emit hard line breaks and produce CS8967. Render the
        // arguments inline — `(a, b)` — so the hole keeps to a single physical line.
        if (SemanticContext.InFlatInterpolationHole)
        {
            return BuildInlineArguments(
                argumentList
                    .Arguments);
        }

        return BuildChopped(
            argumentList
                .Arguments
                .Select(
                    RenderArgument)
                .ToList(),
            SeparatorComments(
                argumentList
                    .Arguments),
            linePrefix,
            openParenTrailing: CommentVisitor.BuildTrailing(
                argumentList
                    .OpenParenToken));
    }

    /// <summary>
    /// True when the list holds exactly one argument and that argument is a simple
    /// (non-chain-bodied) lambda. Plan 4 Task 24f gap 6: such a list renders inline —
    /// <c>.Where(item =&gt; item &gt; 0)</c> on one line — rather than chopping.
    /// </summary>
    private static bool IsSingleInlineLambdaArgument(
        ArgumentListSyntax argumentList)
        => argumentList.Arguments is [{ Expression: LambdaExpressionSyntax lambda }] && LambdaVisitor.IsInlineLambda(lambda);

    private static DocConcat BuildInlineSingleArgument(
        ArgumentSyntax argument)
        => new DocConcat(
            [
                new DocText(
                    "("),
                RenderArgument(
                    argument),
                new DocText(
                    ")"),
            ]);

    private static Doc RenderArgument(
        ArgumentSyntax argument)
        => RenderWithPrefix(argument, argument.Expression, ArgumentPrefix(argument));

    private static DocConcat RenderWithPrefix(
        SyntaxNode argument,
        ExpressionSyntax expression,
        string prefix)
    {
        // An own-line comment above an argument (`// note\n2`) is parked in the
        // argument node's leading trivia — emit it on its own line(s) above the
        // argument so it survives the round-trip.
        var leadingComment
            = CommentVisitor.BuildLeading(
                argument);

        var expressionDoc
            = ExpressionVisitor.Build(
                expression);

        if (prefix.Length == 0)
        {
            return new DocConcat(
                [
                    leadingComment,
                    expressionDoc
                ]);
        }

        return new DocConcat(
            [
                leadingComment,
                new DocText(
                    prefix),
                expressionDoc
            ]);
    }

    private static string ArgumentPrefix(
        ArgumentSyntax argument)
    {
        // `name: ` for named args, `ref `/`out `/`in `/`scoped ref ` for ref-kinds.
        // Either, both, or neither may appear. The C# syntax orders them
        // `name: out value` — NameColon FIRST, then RefKindKeyword — so the prefix
        // must concatenate in that order or the output stops parsing.
        // `.Text` rather than `.ValueText` preserves a leading `@` escape for an
        // identifier that collides with a C# keyword (e.g. a parameter named
        // `@implicit`). The ref-kind keyword has no `@` form so either works there.
        var nameColon
            = argument
                .NameColon is null
                ? ""
                : $"{argument
                    .NameColon
                    .Name
                    .Identifier
                    .Text}: ";

        var refKind
            = argument
                .RefKindKeyword
                .IsKind(
                    SyntaxKind.None)
                ? ""
                : $"{argument
                    .RefKindKeyword
                    .ValueText} ";

        return $"{nameColon}{refKind}";
    }

    private static DocConcat BuildInlineArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        var docList
            = new List<Doc>(
                arguments.Count * 2 + 1)
            {
                new DocText(
                    "("),
            };

        for (
            var index = 0;
            index < arguments.Count;
            index++)
        {
            if (index > 0)
            {
                docList
                    .Add(
                        new DocText(
                            ", "));
            }

            docList
                .Add(
                    RenderArgument(
                        arguments[index]));
        }

        docList
            .Add(
                new DocText(
                    ")"));

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// Builds the per-argument trailing comment Docs: a <c>// note</c> stranded
    /// between an argument's <c>,</c> and the next argument is parked on the
    /// separator comma's trailing trivia. The LAST argument has no following
    /// separator, so its <c>// note</c> sits on the argument's own trailing
    /// trivia instead — checked as a fallback. Missing/comment-less slots are
    /// <see cref="DocEmpty"/>.
    /// </summary>
    private static Doc[] SeparatorComments<TNode>(
        SeparatedSyntaxList<TNode> nodes)
        where TNode : SyntaxNode
    {
        var comments
            = new Doc[nodes.Count];

        for (
            var index = 0;
            index < nodes.Count;
            index++)
        {
            comments[index]
                = index < nodes.SeparatorCount
                    ? CommentVisitor.BuildTrailing(
                        nodes
                            .GetSeparator(
                                index))
                    : CommentVisitor.BuildTrailing(
                        nodes[index]);
        }

        return comments;
    }

    public static Doc Build(
        AttributeArgumentListSyntax argumentList)
    {
        if (argumentList.Arguments.Count == 0)
        {
            return new DocText(
                "()");
        }

        return BuildChopped(
            argumentList
                .Arguments
                .Select(
                    RenderAttributeArgument)
                .ToList(),
            SeparatorComments(
                argumentList
                    .Arguments),
            linePrefix: "",
            openParenTrailing: CommentVisitor.BuildTrailing(
                argumentList
                    .OpenParenToken));
    }

    private static string AttributeArgumentPrefix(
        AttributeArgumentSyntax argument)
    {
        // Attribute args have either `NameColon` (positional named: `name: value`)
        // or `NameEquals` (property/field: `Name = value`), but never both.
        if (argument
                .NameEquals is not null)
        {
            return $"{argument
                .NameEquals
                .Name
                .Identifier
                .Text} = ";
        }

        if (argument
                .NameColon is not null)
        {
            return $"{argument
                .NameColon
                .Name
                .Identifier
                .Text}: ";
        }

        return "";
    }

    private static DocConcat BuildChopped(
        List<Doc> argumentDocs,
        IReadOnlyList<Doc> separatorComments,
        string linePrefix,
        Doc openParenTrailing)
    {
        // Shape: `(\n    arg1,\n    arg2,\n    argN)` — open paren, then each
        // argument on its own hard line at +1 indent, with `,` after every arg
        // except the last and `)` glued to the last arg's line. Inside a chain
        // segment `linePrefix` carries the chain-dot outdent text so each wrapped
        // argument sits a full +1 indent past the segment's `.Method(`.
        //
        // `openParenTrailing` carries any same-line `// note` parked on the
        // OpenParenToken's trailing trivia: `new T( // label\n    arg)`. Without
        // emitting it the comment is silently dropped and round-trip fails.
        var docList
            = new List<Doc>(
                argumentDocs.Count * 3 + 2)
            {
                new DocText(
                    "("),
                openParenTrailing,
                new DocIndent(
                    1,
                    BuildChoppedItems(
                        argumentDocs,
                        linePrefix,
                        separatorComments)),
            };

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildChoppedItems(
        List<Doc> argumentDocs,
        string linePrefix,
        IReadOnlyList<Doc> separatorComments)
    {
        var docList
            = new List<Doc>(
                argumentDocs.Count * 5 + 1);

        for (
            var index = 0;
            index < argumentDocs.Count;
            index++)
        {
            var isLast
                = index
                    == argumentDocs.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            if (linePrefix.Length > 0)
            {
                docList
                    .Add(
                        new DocText(
                            linePrefix));
            }

            // Inside a chain segment's argument list (linePrefix set), wrap the argument
            // so its OWN wrapped continuation lines indent one level past the receiver —
            // a `holder.Id` arg renders `holder` then `.Id` a further +4 in, not flush
            // with the receiver. The linePrefix above still positions the receiver's
            // first line; the indent only affects the argument's continuation lines.
            docList
                .Add(
                    linePrefix.Length > 0
                        ? new DocIndent(
                            1,
                            argumentDocs[index])
                        : argumentDocs[index]);

            if (isLast)
            {
                var lastTrailing
                    = separatorComments[index];

                // The last argument's own same-line trailing comment is emitted
                // INSIDE the parens, after the arg, on the same line — and the
                // closing `)` then drops to the next line because the comment
                // consumes everything to end-of-line. Without the line break
                // `arg // note)` would parse with `)` inside the comment.
                docList
                    .Add(
                        lastTrailing);

                if (lastTrailing is not DocEmpty)
                {
                    docList
                        .Add(
                            new DocLine(
                                LineMode.Hard));
                }

                docList
                    .Add(
                        new DocText(
                            ")"));

                continue;
            }

            docList
                .Add(
                    new DocText(
                        ","));

            // A `// note` stranded after this argument's comma is parked on the
            // separator's trailing trivia — emit it after the `,` on the same line.
            docList
                .Add(
                    separatorComments[index]);
        }

        return new DocConcat(
            docList);
    }

    private static Doc RenderAttributeArgument(
        AttributeArgumentSyntax argument)
        => RenderWithPrefix(argument, argument.Expression, AttributeArgumentPrefix(argument));
}
