using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using CSharpNode = Microsoft.CodeAnalysis.SyntaxNode;

namespace Csf.Razor;

/// <summary>
/// Whether the page has whitespace already where a run of markup in a block of code starts,
/// on every way that leads there.
/// </summary>
internal static class MarkupStarts
{
    /// <summary>
    /// The answer for each stand-in of <paramref name="code"/>. <paramref name="isSpaced"/> is
    /// the page's state in front of the code, <paramref name="endSpaced"/> says of each run
    /// whether the page has whitespace behind it. A run in a function starts wherever the
    /// function is called, so nothing is known there; one in a loop may follow any run of it,
    /// and behind C# that may write to the page itself nothing is known either.
    /// </summary>
    public static ImmutableArray<bool> AreSpaced(
        string code,
        ImmutableArray<bool> endSpaced,
        bool isSpaced)
    {
        var starts
            = new bool[endSpaced.Length];

        if (!isSpaced
            || starts.Length == 0)
        {
            return
                [
                    ..starts,
                ];
        }

        var block
            = SyntaxFactory.ParseStatement($"{{{code}\n}}");

        // What may leave the page without whitespace: a run that ends so, a call that writes.
        List<CSharpNode> unspaced
            = [];

        List<(CSharpNode Statement, int Index)> runs
            = [];

        foreach (var node in block.DescendantNodes())
        {
            if (node is ExpressionStatementSyntax
                && CodeText.Next(
                    node.ToString(),
                    0) is
                {
                    Kind: CodeTextKind.Markup,
                } standIn)
            {
                runs.Add(
                    (node,
                     standIn.Index));

                if (!endSpaced[standIn.Index])
                {
                    unspaced.Add(node);
                }
            }
            else if (IsAWrite(node))
            {
                unspaced.Add(node);
            }
        }

        foreach (var (statement, index) in runs)
        {
            var isInFunction
                = statement
                    .Ancestors()
                    .Any(
                        static node => node is LocalFunctionStatementSyntax
                            or AnonymousFunctionExpressionSyntax);

            var loop
                = statement
                    .Ancestors()
                    .LastOrDefault(
                        static node => node is ForStatementSyntax
                            or CommonForEachStatementSyntax
                            or WhileStatementSyntax
                            or DoStatementSyntax);

            starts[index]
                = !isInFunction
                && !unspaced.Exists(
                    other => other.SpanStart < statement.SpanStart
                        || loop
                            ?.Span
                            .Contains(other.Span)
                            == true);
        }

        return
            [
                ..starts,
            ];
    }

    /// <summary>Whether the C# may write to the page itself, besides its runs of markup.</summary>
    public static bool MayWrite(
        string code)
        => SyntaxFactory.ParseStatement($"{{{code}\n}}")
            .DescendantNodes()
            .Any(IsAWrite);

    // A call without an object is one of the view's own members or functions, and one whose
    // result nobody takes is there for what it does: `WriteLiteral("$");`,
    // `Html.RenderPartial("Row");`.
    private static bool IsAWrite(
        CSharpNode node)
    {
        if (node is not InvocationExpressionSyntax call)
        {
            return false;
        }

        if (call.Expression is IdentifierNameSyntax or GenericNameSyntax)
        {
            return call
                .Expression
                .ToString()
                != "nameof"
                && CodeText.Next(
                    call.ToString() + ";",
                    0) is null;
        }

        var user
            = call
                .Ancestors()
                .First(
                    static parent => parent is not (AwaitExpressionSyntax
                        or ConditionalAccessExpressionSyntax
                        or ParenthesizedExpressionSyntax
                        or PostfixUnaryExpressionSyntax));

        return user is ExpressionStatementSyntax
            || user is AssignmentExpressionSyntax
            {
                Left: IdentifierNameSyntax
                {
                    Identifier.ValueText: "_",
                },
            }
            || user is UsingStatementSyntax
                or EqualsValueClauseSyntax
                {
                    Parent.Parent.Parent: UsingStatementSyntax,
                }
                && call.Expression is not MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "BeginForm" or "BeginRouteForm",
                }
            || call.Expression is MemberAccessExpressionSyntax
            {
                Expression: ThisExpressionSyntax or BaseExpressionSyntax,
            }
            || call
                .ArgumentList
                .Arguments
                .Any(
                    static argument => argument
                        .Expression is IdentifierNameSyntax
                    {
                        Identifier.ValueText: "Output",
                    });
    }
}
