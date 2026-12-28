using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.AspNetCore.Razor.Language.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using RazorNode = Microsoft.AspNetCore.Razor.Language.Syntax.SyntaxNode;

namespace Csf.Razor;

/// <summary>Reads a view's text with the parser the Razor compiler uses.</summary>
internal static partial class ViewParser
{
    private static readonly RazorParserOptions Options
        = RazorParserOptions.Create(
            RazorLanguageVersion.Latest,
            RazorFileKind.Legacy,
            builder =>
            {
                builder.UseRoslynTokenizer
                    = true;

                builder.CSharpParseOptions
                    = CSharpParseOptions.Default;

                builder.Directives
                    = ViewDirectives.All;
            });

    /// <summary>
    /// What stands between the name of a <c>@section</c> or <c>@functions</c> and its brace
    /// besides whitespace: a C# comment, or nothing.
    /// </summary>
    public static string CommentBeforeTheBrace(
        RazorNode directive)
    {
        List<string> comments
            = [];

        foreach (var node in directive.DescendantNodes())
        {
            if (node is RazorMetaCodeSyntax
                && node.ToString() == "{")
            {
                break;
            }

            if (node is UnclassifiedTextLiteralSyntax
                && !string.IsNullOrWhiteSpace(node.ToString()))
            {
                comments.Add(
                    node
                        .ToString()
                        .Trim());
            }
        }

        return string.Join(
            ' ',
            comments);
    }

    /// <summary>
    /// The number of children that are the statement: looking for an <c>else</c>, the parser
    /// takes the comments behind the last <c>}</c> along.
    /// </summary>
    public static int CountWithoutWhatFollows(
        ImmutableArray<RazorNode> children)
    {
        var count
            = children.Length;

        while (count > 0
            && (children[
                count - 1] is RazorCommentBlockSyntax
                || string.IsNullOrWhiteSpace(
                    children[
                        count - 1]
                        .ToString())))
        {
            count--;
        }

        return count;
    }

    /// <summary>
    /// A name starts with a letter in HTML. The parser takes the 5 of <c>a &lt;5</c> for one,
    /// and nothing at all in <c>a &lt; b</c>.
    /// </summary>
    public static bool IsTagName(
        string name)
        => name.Length > 0
        && char.IsAsciiLetter(name[0]);

    /// <summary>
    /// Whether the view's line breaks are its layout, and stay: it writes text without a tag of
    /// HTML, such as a <c>robots.txt</c> or the text of a mail, it says that it is something else,
    /// or it writes XML, where all whitespace is content and no name means what it does in HTML. A view that writes nothing
    /// itself, such as <c>_ViewImports.cshtml</c>, does neither.
    /// </summary>
    public static bool KeepsItsLines(
        RazorNode root,
        string source)
    {
        var writes
            = false;

        var isHtml
            = false;

        var isFirstTag
            = true;

        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case MarkupStartTagSyntax
                    {
                        IsMarkupTransition: false,
                    } start:
                {
                    if (isFirstTag
                        && IsRootOfXml(start)
                        || HoldsWhatHtmlDoesNot(start))
                    {
                        return true;
                    }

                    isFirstTag
                        = false;

                    isHtml
                        |= IsHtml(
                            source,
                            start);

                    break;
                }
                case MarkupEndTagSyntax
                    {
                        IsMarkupTransition: false,
                    } end:
                {
                    isHtml
                        |= HtmlNames.IsKnown(
                            end
                                .Name
                                .Content)
                        && !IsInADocumentComment(
                            node.Position,
                            source);

                    break;
                }
                case MarkupTextLiteralSyntax:
                {
                    var text
                        = node.ToString();

                    if (!writes
                        && text
                            .AsSpan()
                            .TrimStart()
                            .StartsWith(
                                "<?xml",
                                StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    writes
                        |= !string.IsNullOrWhiteSpace(text);

                    isHtml
                        |= IsHtmlInText(text);

                    break;
                }
                case CSharpImplicitExpressionSyntax
                    or CSharpExplicitExpressionSyntax:
                {
                    writes
                        = true;

                    break;
                }
                case CSharpStatementLiteralSyntax:
                {
                    var code
                        = node.ToString();

                    if (XmlContentType()
                        .IsMatch(code)
                        || WrittenContentType.IsText(code))
                    {
                        return true;
                    }

                    writes
                        |= WriteInCode()
                            .IsMatch(code);

                    break;
                }
            }
        }

        return !isHtml
            && (writes || !isFirstTag);
    }

    // `<rss>`, `<feed xmlns="...">`, `<soap:Envelope>`: the first tag of the view.
    private static bool IsRootOfXml(
        MarkupStartTagSyntax start)
    {
        var name
            = start
                .Name
                .Content;

        if (XmlRoot()
            .IsMatch(name))
        {
            return true;
        }

        return name.ToUpperInvariant() is not ("HTML"
            or "MATH"
            or "SVG")
            && start
                .Attributes
                .OfType<MarkupAttributeBlockSyntax>()
                .Any(
                    static attribute => attribute
                        .Name
                        .ToString()
                        .Equals(
                            "xmlns",
                            StringComparison.OrdinalIgnoreCase)
                        && attribute.Value
                            ?.ToString()
                            .Contains(
                                "xhtml",
                                StringComparison.OrdinalIgnoreCase)
                            != true);
    }

    [GeneratedRegex(
        "^(feed|gpx|kml|opml|plist|rss|sitemapindex|urlset|(?!vc:)[a-z][^:]*:.+)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex XmlRoot();

    // `<link>https://...</link>`: in HTML the two hold nothing.
    private static bool HoldsWhatHtmlDoesNot(
        MarkupStartTagSyntax start)
        => start
            .Name
            .Content
            .ToUpperInvariant() is "LINK" or "SOURCE"
        && start
            .ForwardSlash
            .IsMissingOrNone()
        && start.Parent is MarkupElementSyntax
        {
            MarkupEndTag: { } end,
        } element
        && end
            .Name
            .Content
            .Equals(
                start
                    .Name
                    .Content,
                StringComparison.OrdinalIgnoreCase)
        && element
            .Body
            .Any(
                static node => !string.IsNullOrWhiteSpace(node.ToString()));

    // A known name with an attribute or a `/`, or one that is no word to be filled in: a text may
    // hold `<https://...>`, `<name@host>`, `List<object>` and `<title>`.
    private static bool IsHtml(
        string source,
        MarkupStartTagSyntax start)
    {
        var name
            = start
                .Name
                .Content;

        var end
            = start
                .Name
                .EndPosition;

        // `<h@(level)>`.
        if (source
            .AsSpan(end)
            .StartsWith("@("))
        {
            return true;
        }

        return HtmlNames.IsKnown(name)
            && (HtmlNames.IsUnmistakable(name)
                || !start
                    .ForwardSlash
                    .IsMissingOrNone()
                || start
                    .Attributes
                    .Any(static node => node is MarkupAttributeBlockSyntax))
            && (end == source.Length
                || HtmlNames.IsWhitespace(source[end])
                || source[end] is '>' or '/')
            && !IsInADocumentComment(
                start.Position,
                source);
    }

    // `/// <summary>`, in a view that writes C#.
    private static bool IsInADocumentComment(
        int position,
        string source)
    {
        var line
            = source.LastIndexOf(
                '\n',
                position)
            + 1;

        return source
            .AsSpan(
                line,
                Math.Max(
                    0,
                    position - line))
            .TrimStart()
            .StartsWith("///");
    }

    // In the text of an `@:` line the parser reads no tags.
    private static bool IsHtmlInText(
        string text)
        => TagInText()
            .Matches(text)
            .Any(
                static tag => tag
                    .Groups["name"]
                    .Value is var name
                    && (name.Length == 0
                        || HtmlNames.IsKnown(name)
                            && (tag
                                .Groups["end"]
                                .Length
                                > 0
                                || tag
                                    .Groups["attribute"]
                                    .Success
                                || HtmlNames.IsUnmistakable(name))));

    [GeneratedRegex(
        """<!doctype\s+html|<(?<end>/?)(?<name>[a-z][\w:.-]*)(?=[\s/>]|$)(?<attribute>\s[^<>]*=|\s*/>)?""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TagInText();

    [GeneratedRegex(
        """\bContentType\s*=\s*"[^"]*(?<!\bxhtml\+)xml""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex XmlContentType();

    [GeneratedRegex("Write|Render")]
    private static partial Regex WriteInCode();

    /// <summary>The C# between the braces of <c>@functions</c>.</summary>
    public static RazorNode? MembersOf(
        RazorNode directive)
        => directive
            .DescendantNodes()
            .OfType<RazorMetaCodeSyntax>()
            .Where(
                static node => node.ToString() == "{")
            .Select(
                static brace => brace
                    .Parent
                    .ChildNodes()
                    .FirstOrDefault(
                        node => node.Position >= brace.EndPosition
                            && node is CSharpCodeBlockSyntax))
            .FirstOrDefault();

    public static RazorSyntaxTree Parse(
        string text,
        CancellationToken cancellationToken = default)
        => RazorSyntaxTree.Parse(
            RazorSourceDocument.Create(
                text,
                "view.cshtml"),
            Options,
            cancellationToken);
}
