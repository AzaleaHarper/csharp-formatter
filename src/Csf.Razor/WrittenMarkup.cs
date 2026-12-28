using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Razor;

/// <summary>
/// C# that writes markup, which Razor does not encode: in a value in quotes a quote of it ends
/// the value. By the names of ASP.NET Core and those the view itself gives to markup; what a
/// property from elsewhere holds its name does not say (csf's spec, section 13).
/// </summary>
internal sealed partial class WrittenMarkup(
    string source)
{
    private HashSet<string>? _names;

    private HashSet<string> Names
        => _names
            ??=
            [
                ..TypedName()
                    .Matches(source)
                    .Select(NameOf),
                ..source
                    .Split(';')
                    .SelectMany(NamesIn),
            ];

    public bool IsIn(
        string code)
        => IsWrittenBy(code)
        || SyntaxFactory.ParseTokens(code)
            .Any(
                token => Names.Contains(token.ValueText));

    /// <summary>By the names of ASP.NET Core alone.</summary>
    public static bool IsWrittenBy(
        string code)
        => WritesMarkup()
            .IsMatch(code);

    // Of the methods of `Html` those give a string, which Razor encodes.
    [GeneratedRegex(
        """\.Raw\(|\bSerialize\(|HtmlString|HtmlContent|TagBuilder|Localizer\s*\[|\bComponent\.|\bHtml\.(?!(AttributeEncode|DisplayName|DisplayNameFor|DisplayText|DisplayTextFor|Encode|FormatValue|GenerateIdFromName|Id|IdFor|Name|NameFor|Value|ValueFor)\b)\w+\s*(<[^()]*>)?\(""")]
    private static partial Regex WritesMarkup();

    // In one statement, each name that is given a value in front of the last markup.
    private static IEnumerable<string> NamesIn(
        string statement)
        => Markup()
            .Matches(statement) is
        [
            ..,
            var last,
        ]
        ? GivenName()
            .Matches(statement[..last.Index])
            .Select(NameOf)
        : [];

    [GeneratedRegex(
        """\.Raw\(|Serialize\(|HtmlString\(|HtmlContentBuilder\b|\bnew\s+TagBuilder\b|@<|\bHtml\.(Partial|Display|Editor)\w*\(""")]
    private static partial Regex Markup();

    // `class="a"` and `class=@a` are attributes; what C# adds to a string is a string.
    [GeneratedRegex("""\b(?<name>\w+)\s*=(?![=>"']|@(?!<))""")]
    private static partial Regex GivenName();

    private static string NameOf(
        Match match)
        => match
            .Groups["name"]
            .Value;

    [GeneratedRegex(
        """\b(IHtmlContent|IHtmlLocalizer(<[^<>]*>)?|IViewLocalizer|HelperResult|(Localized)?HtmlString|Func<[^;=()]*(IHtmlContent|HelperResult)>)\??\s+(?<name>\w+)""")]
    private static partial Regex TypedName();
}
