using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method/ctor/op/indexer parameter list. Spec § 4.3 (chop_always):
/// any non-empty list ALWAYS chops with one parameter per line; empty <c>()</c> stays
/// inline. The closing token sits at the end of the last parameter's line, never on
/// its own line. C# disallows trailing commas in parameter lists, so the spec's
/// trailing-comma rule (§ line 146) does not apply here.
/// </summary>
/// <remarks>
/// Handles both <see cref="ParameterListSyntax"/> (round brackets — methods, ctors,
/// operators, conversion operators) and <see cref="BracketedParameterListSyntax"/>
/// (square brackets — indexers). The bracket pair is selected from the syntax kind;
/// the chop rule is identical for both.
/// </remarks>
internal static class ParameterListVisitor
{
    public static Doc Build(
        BaseParameterListSyntax parameterList)
    {
        var brackets
            = BracketsFor(
                parameterList);

        // A parameter list with interleaved preprocessor directives — a parameter parked
        // inside an `#if`/`#endif` (issue #238) — cannot be safely re-chopped: the
        // per-parameter renderer drops the directive trivia and the disabled-text parameter
        // it brackets, changing the token stream. Preserve the whole list verbatim so every
        // directive and parameter survives, mirroring the "contains directives -> leave
        // alone" guards in the rewriters.
        if (parameterList.ContainsDirectives)
        {
            return VerbatimDoc(
                parameterList);
        }

        if (parameterList.Parameters.Count == 0)
        {
            return new DocText(
                $"{brackets
                    .Open}{brackets
                    .Close}");
        }

        return new DocConcat(
            [
                new DocText(
                    brackets
                        .Open),
                new DocIndent(
                    1,
                    BuildChoppedParameters(
                        brackets
                            .Close,
                        parameterList
                            .Parameters)),
            ]);
    }

    private static (string Open, string Close) BracketsFor(
        BaseParameterListSyntax parameterList)
        => parameterList switch
        {
            BracketedParameterListSyntax => (
                Open: "[",
                Close: "]"),
            ParameterListSyntax => (
                Open: "(",
                Close: ")"),
            _ => throw new NotImplementedException($"parameter list kind {parameterList.GetType().Name} is not supported"),
        };

    /// <summary>
    /// Reproduces the parameter list's source text byte-for-byte: the opening bracket on
    /// the current line, then every subsequent source line at column zero so a directive
    /// (<c>#if</c> / <c>#endif</c>) lands flush-left per spec § 4.14 and a disabled-text
    /// parameter keeps its baked-in indent. Used only when the list carries interleaved
    /// directives; the structured chopper handles every other list.
    /// </summary>
    private static DocConcat VerbatimDoc(
        BaseParameterListSyntax parameterList)
    {
        var lines
            = parameterList
                .WithoutTrivia()
                .ToFullString()
                .Split(
                    '\n');

        List<Doc> docList
            = new(
                lines.Length * 2)
            {
                new DocText(
                    lines[0]
                        .TrimEnd(
                            '\r')),
            };

        for (
            var index
                = 1;
            index < lines.Length;
            index++)
        {
            docList
                .Add(
                    DocColumnZeroLine.Instance);

            docList
                .Add(
                    new DocText(
                        lines[index]
                            .TrimEnd(
                                '\r')));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildChoppedParameters(
        string closingBracket,
        SeparatedSyntaxList<ParameterSyntax> parameters)
    {
        List<Doc> docList
            = new(
                parameters.Count * 2);

        for (
            var index
                = 0;
            index < parameters.Count;
            index++)
        {
            var isLastParameter
                = index
                    == parameters.Count - 1;

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    new DocText(
                        ParameterText(
                            closingBracket,
                            isLastParameter,
                            parameters[index])));
        }

        return new DocConcat(
            docList);
    }

    private static string ParameterText(
        string closingBracket,
        bool isLastParameter,
        ParameterSyntax parameter)
    {
        // NormalizeWhitespace gives canonical spacing inside attributes, modifiers,
        // type, identifier, and default-value clause for a single parameter. A constant
        // verbatim escaped-quote interpolated default value is kept intact by
        // SafeNormalizedText (issue #241).
        var raw
            = NormalizedText
                .SafeNormalizedText(
                    parameter)
                .Trim();

        return isLastParameter
            ? $"{raw}{closingBracket}"
            : $"{raw},";
    }
}
