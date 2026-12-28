using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Razor;

internal enum CodeTextKind
{
    Comment,
    Markup,
    Template,
}

/// <summary>
/// The C# that stands in for what is not C# in a view's code while C#'s own rules lay it out:
/// a call for a run of markup, a name for a template inside an expression, a comment for a
/// Razor comment.
/// </summary>
internal static partial class CodeText
{
    /// <summary>What every stand-in starts with.</summary>
    public const string Mark
        = "__csf_";

    public static string Comment(
        int index)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"/*__csf_comment_{index}__*/");

    /// <summary>Whether a file's own text could be taken for one of these.</summary>
    public static bool IsIn(
        string source)
        => source.Contains(
            Mark,
            StringComparison.Ordinal);

    public static string Markup(
        int index)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"__csf_markup_{index}__();");

    /// <summary>The first stand-in from <paramref name="start"/> on, or null.</summary>
    public static (int Index, CodeTextKind Kind, TextSpan Span)? Next(
        string code,
        int start)
    {
        var match
            = StandIn()
                .Match(
                    code,
                    start);

        if (!match.Success)
        {
            return null;
        }

        return (int.Parse(
                    match
                        .Groups["index"]
                        .ValueSpan,
                    CultureInfo.InvariantCulture),
                Enum.Parse<CodeTextKind>(
                    match
                        .Groups["kind"]
                        .ValueSpan,
                    ignoreCase: true),
                TextSpan.FromBounds(
                    match.Index,
                    match.Index + match.Length));
    }

    [GeneratedRegex(
        """/\*__csf_(?<kind>comment)_(?<index>\d+)__\*/|__csf_(?<kind>markup)_(?<index>\d+)__\(\);|__csf_(?<kind>template)_(?<index>\d+)__""",
        RegexOptions.CultureInvariant)]
    private static partial Regex StandIn();

    public static string Template(
        int index)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"__csf_template_{index}__");
}
