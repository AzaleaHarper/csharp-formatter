using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method/ctor/op/indexer parameter list. Spec § 4.3 (chop_always):
/// any non-empty list ALWAYS chops with one parameter per line; empty <c>()</c> stays
/// inline. The closing <c>)</c> sits at the end of the last parameter's line, never on
/// its own line. C# disallows trailing commas in parameter lists, so the spec's
/// trailing-comma rule (§ line 146) does not apply here.
/// </summary>
internal static class ParameterListVisitor
{
    public static Doc Build(ParameterListSyntax parameterList)
    {
        if (parameterList.Parameters.Count == 0)
        {
            return new DocText("()");
        }

        return new DocConcat(
            [
                new DocText("("),
                new DocIndent(1, BuildChoppedParameters(parameterList.Parameters)),
            ]);
    }

    private static DocConcat BuildChoppedParameters(SeparatedSyntaxList<ParameterSyntax> parameters)
    {
        var docList = new List<Doc>(parameters.Count * 2);
        for (var index = 0; index < parameters.Count; index++)
        {
            var isLastParameter = index == parameters.Count - 1;
            docList.Add(new DocLine(LineMode.Hard));
            docList.Add(new DocText(ParameterText(parameters[index], isLastParameter)));
        }
        return new DocConcat(docList);
    }

    private static string ParameterText(ParameterSyntax parameter, bool isLastParameter)
    {
        // NormalizeWhitespace gives canonical spacing inside attributes, modifiers,
        // type, identifier, and default-value clause for a single parameter.
        var raw = parameter.NormalizeWhitespace().ToFullString().Trim();
        return isLastParameter ? $"{raw})" : $"{raw},";
    }
}
