using System.Text;
using Csf.Domain;
using Csf.Layout;
using Csf.Razor;
using Csf.Render;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

/// <summary>
/// The C# of one view, laid out by the passes a <c>.cs</c> file takes, each checked by the
/// round-trip check: the rewrites that need only the syntax, two columns a level. The piece is
/// wrapped in a type, which is taken off again. Without the rewrites, <paramref name="layoutOnly"/>,
/// the C# keeps every token, so that the tests can compare what the compiler makes of a view.
/// </summary>
internal sealed class ViewPieces(
    CsfOptions options,
    IReadOnlySet<string> valueNames,
    bool layoutOnly = false)
    : ICSharpPieces
{
    // Marks a line the margin must not move, until WithMargin takes it off.
    private const char FixedLine
        = '\uE001';

    private const string InMethod
        = "internal class View { private async Task Write() {\n";

    private const string InType
        = "internal class View {\n";

    private readonly Dictionary<
        (PieceKind Kind, string Code, int Width),
        FormattedPiece>
            _formatted
                = [];

    public string Flat(
        string expression)
    {
        var piece
            = Formatted(
                expression,
                PieceKind.Expression,
                int.MaxValue / 2);

        var text
            = Render(
                CSharpDocBuilder.BuildFlatInView(
                    (ExpressionSyntax)NodeOf(
                        PieceKind.Expression,
                        piece.Root),
                    valueNames),
                prefix: "",
                int.MaxValue / 2);

        Check(
            PieceKind.Expression,
            piece.Root,
            text);

        return text.Contains(
            '\n',
            StringComparison.Ordinal)
            ? throw new UnreadableViewException(
                "an expression that needs more than one line")
            : text;
    }

    public string LayOut(
        string code,
        PieceKind kind,
        int margin,
        string prefix,
        int suffix)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return "";
        }

        var width
            = SpecConstants.MaxLineLength
            - margin
            - suffix;

        var piece
            = Formatted(
                code,
                kind,
                width);

        if (kind is PieceKind.Members or PieceKind.Statements)
        {
            return WithMargin(
                piece.Body,
                margin,
                prefix);
        }

        var node
            = NodeOf(
                kind,
                piece.Root);

        var text
            = Render(
                CSharpDocBuilder.BuildInView(
                    node,
                    valueNames),
                prefix,
                width);

        Check(
            kind,
            piece.Root,
            text[prefix.Length..]);

        // The wrapper is one line in front of the piece.
        var lines
            = WithoutIndent(
                text.Split('\n'),
                CSharpSyntaxTree.ParseText(
                    Wrapped(
                        kind,
                        text[prefix.Length..])),
                columns: 0,
                firstLine: 1);

        return WithMargin(
            string.Join(
                '\n',
                lines),
            margin,
            prefix: "");
    }

    private FormattedPiece Formatted(
        string code,
        PieceKind kind,
        int width)
    {
        if (_formatted.TryGetValue(
            (kind,
             code,
             width),
            out var known))
        {
            return known;
        }

        // The type, and the method when there is one, stand one level out each.
        var levels
            = kind == PieceKind.Members
            ? 1
            : 2;

        var (text,
             root)
            = FormatRunner.FormatViewPiece(
                width
                    + levels * SpecConstants.IndentWidthRazor,
                options,
                Wrapped(
                    kind,
                    code),
                valueNames,
                layoutOnly);

        var lines
            = text
                .TrimEnd('\n')
                .Split('\n');

        FormattedPiece piece
            = new(
                string.Join(
                    '\n',
                    WithoutIndent(
                        lines[
                            (2 * levels)..^levels],
                        root.SyntaxTree,
                        2 * levels,
                        levels * SpecConstants.IndentWidthRazor)),
                root);

        _formatted.Add(
            (kind,
             code,
             width),
            piece);

        return piece;
    }

    // A line inside a verbatim string starts where the string has it start.
    private static IEnumerable<string> WithoutIndent(
        string[] lines,
        SyntaxTree tree,
        int firstLine,
        int columns)
    {
        var fixedLines
            = FixedLines(tree);

        for (var index = 0;
             index < lines.Length;
             index++)
        {
            yield return fixedLines.Contains(
                firstLine + index)
                ? $"{FixedLine}{lines[index]}"
                : lines[index][
                    Math.Min(
                        columns,
                        lines[index].Length
                            - lines[index]
                                .TrimStart(' ')
                                .Length)..];
        }
    }

    // The lines that start inside a string or a comment: csf writes those as they are.
    private static HashSet<int> FixedLines(
        SyntaxTree tree)
    {
        HashSet<int> lines
            = [];

        var root
            = tree.GetRoot();

        void AddLinesIn(
            Microsoft.CodeAnalysis.Text.TextSpan span)
        {
            var place
                = tree.GetLineSpan(span);

            for (var line
                     = place
                         .StartLinePosition
                         .Line
                     + 1;
                 line
                     <= place
                         .EndLinePosition
                         .Line;
                 line++)
            {
                lines.Add(line);
            }
        }

        foreach (var node in root.DescendantNodesAndTokens())
        {
            if (node.AsNode() is InterpolatedStringExpressionSyntax
                || node
                    .AsToken()
                    .Value is string)
            {
                AddLinesIn(node.Span);
            }
        }

        foreach (var trivia in root.DescendantTrivia())
        {
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                AddLinesIn(trivia.Span);
            }
        }

        return lines;
    }

    private static string WithMargin(
        string text,
        int margin,
        string prefix)
    {
        StringBuilder moved
            = new(prefix);

        var isFirst
            = true;

        foreach (var line in text.Split('\n'))
        {
            if (!isFirst)
            {
                moved.Append('\n');
            }

            if (line.StartsWith(FixedLine))
            {
                moved.Append(
                    line,
                    1,
                    line.Length - 1);
            }
            else
            {
                moved
                    .Append(
                        ' ',
                        isFirst
                            || line.Length == 0
                            ? 0
                            : margin)
                    .Append(line);
            }

            isFirst
                = false;
        }

        return moved.ToString();
    }

    private static SyntaxNode NodeOf(
        PieceKind kind,
        CompilationUnitSyntax root)
    {
        var statements
            = root
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First()
                .Body!
                .Statements;

        return statements switch
        {
            [
                ReturnStatementSyntax
                {
                    Expression: { } expression,
                },
            ]
                when kind == PieceKind.Expression
                => expression,
            [
                var statement,
            ]
                when kind == PieceKind.Statement
                => statement,
            _ => throw new UnreadableViewException(
                "more than one statement where one is expected"),
        };
    }

    private static string Render(
        Doc doc,
        string prefix,
        int width)
        => new DocRenderer(
            SpecConstants.IndentWidthRazor,
            width)
            .Render(
                prefix.Length == 0
                    ? doc
                    : new DocConcat(
                        [
                            new DocText(prefix),
                            doc,
                        ]))
            .Replace(
                "\r\n",
                "\n",
                StringComparison.Ordinal)
            .TrimEnd('\n');

    private static void Check(
        PieceKind kind,
        CompilationUnitSyntax root,
        string text)
    {
        if (RoundTripCheck.Failure(
            Wrapped(
                kind,
                text),
            root.SyntaxTree) is { } failure)
        {
            throw new UnreadableViewException(failure.Reason);
        }
    }

    private static string Wrapped(
        PieceKind kind,
        string code)
        => kind switch
        {
            PieceKind.Expression => $"{InMethod}return {code}\n;\n}} }}\n",
            PieceKind.Members => $"{InType}{code}\n}}\n",
            _ => $"{InMethod}{code}\n}} }}\n",
        };

    private readonly record struct FormattedPiece(
        string Body,
        CompilationUnitSyntax Root);
}
