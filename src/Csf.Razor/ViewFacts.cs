using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Razor;

/// <summary>What a tag allows csf, as <see cref="ViewSignature"/> sees it.</summary>
/// <param name="IsFreeBeside">Whitespace beside the element is never displayed.</param>
/// <param name="IsFreeInside">Whitespace just inside its tags is never displayed.</param>
/// <param name="KeepsContent">Every character of its content counts.</param>
internal readonly record struct TagFacts(
    bool IsFreeBeside,
    bool IsFreeInside,
    bool KeepsContent);

/// <summary>
/// What <see cref="ViewSignature"/> has to know of a view as a whole, and what it makes of a
/// tag. It is read from the characters Razor writes, with other means than the layout has
/// (<see cref="ViewParser.KeepsItsLines"/>, <see cref="ElementWhitespace"/>), and shares nothing
/// with that but the lists of names.
/// </summary>
internal sealed partial class ViewFacts
{
    /// <summary>Stands for C# in the text of a page or of an attribute.</summary>
    public const char Code
        = '\uFFFC';

    private readonly string _page;

    private readonly HashSet<string> _withEndTag;

    private ViewFacts(
        string code,
        string page)
    {
        _page
            = page;

        _withEndTag
            = NamesIn(
                page,
                EndTag());

        CountsEveryCharacter
            = IsXml(
                code,
                page)
            || SetsATypeOfText(code)
            || !HtmlTag()
                .IsMatch(page)
                && !KnownTag()
                    .Matches(page)
                    .Any(IsHtml)
                && (!string.IsNullOrWhiteSpace(page)
                    || WritingCode()
                        .IsMatch(code));
    }

    /// <summary>The page is a text or XML: its line breaks are its content.</summary>
    public bool CountsEveryCharacter { get; }

    /// <summary>
    /// A name of HTML's void elements that none of this view's end tags has: only then does a
    /// <c>/</c> in front of its <c>&gt;</c> say nothing.
    /// </summary>
    public bool IsVoid(
        string name)
        => HtmlNames.IsVoid(name)
        && !_withEndTag.Contains(name);

    public static ViewFacts Of(
        ViewStream stream)
    {
        StringBuilder code
            = new();

        StringBuilder page
            = new();

        Collect(
            code,
            page,
            stream);

        return new ViewFacts(
            code.ToString(),
            page.ToString());
    }

    private static void Collect(
        StringBuilder code,
        StringBuilder page,
        ViewStream stream)
    {
        foreach (var item in stream.Items)
        {
            switch (item.Kind)
            {
                case StreamItemKind.Text:
                {
                    page.Append(
                        stream.Source,
                        item
                            .Span
                            .Start,
                        item
                            .Span
                            .Length);

                    break;
                }
                case StreamItemKind.Expression:
                {
                    page.Append(Code);

                    break;
                }
                case StreamItemKind.Code or StreamItemKind.Section:
                {
                    code.Append(item.Code);

                    foreach (var run in item.Runs)
                    {
                        page.Append('\n');

                        Collect(
                            code,
                            page,
                            run);
                    }

                    page.Append('\n');

                    break;
                }
            }
        }
    }

    public TagFacts OfStartTag(
        IReadOnlyList<EntryAttribute> attributes,
        bool isClosed,
        string name)
    {
        var isDisplayed
            = !isClosed
            || IsVoid(name);

        var isBeside
            = isDisplayed
            && HtmlNames.IsBlock(name);

        var isInside
            = isDisplayed
            && HtmlNames.IsBlockInside(name);

        // `<select asp-for>` compares the text of an option that has no value of its own.
        var isKept
            = HtmlNames.IsVerbatim(name)
            || name.Equals(
                "option",
                StringComparison.OrdinalIgnoreCase)
                && !attributes.Any(
                    static attribute => ValueAttribute()
                        .IsMatch(attribute.Plain));

        foreach (var attribute in attributes)
        {
            var text
                = WebUtility.HtmlDecode(attribute.Plain);

            if (attribute
                .Name
                .Contains('@'))
            {
                isBeside
                    &= !SpecialWord()
                        .IsMatch(attribute.Code);

                var mayStyle
                    = attribute
                        .Code
                        .Contains(
                            "style",
                            StringComparison.OrdinalIgnoreCase);

                isInside
                    &= !mayStyle;

                isKept
                    |= mayStyle;
            }

            isBeside
                &= !UndisplayedAttribute()
                    .IsMatch(text)
                && !(FloatingAttribute()
                    .IsMatch(text)
                    && name.Equals(
                        "table",
                        StringComparison.OrdinalIgnoreCase));

            isKept
                |= PreservedSpace()
                    .IsMatch(text)
                || PlainTextEditor()
                    .IsMatch(attribute.Text)
                || name.Equals(
                    "table",
                    StringComparison.OrdinalIgnoreCase)
                    && InlineTable()
                        .IsMatch(text);

            if (!StyleAttribute()
                .IsMatch(text))
            {
                continue;
            }

            // `isWide ? "width: 100%" : null` says what it may be.
            if (ReadableStyle()
                    .Match(attribute.Code) is
                {
                    Success: true,
                } style)
            {
                text
                    = text.Replace(
                        Code.ToString(),
                        $";{string.Join(';', style.Groups["text"].Captures)};",
                        StringComparison.Ordinal);
            }

            var isUnreadable
                = UnreadableStyle()
                    .IsMatch(text);

            isKept
                |= isUnreadable
                || DisplayedWhitespace()
                    .IsMatch(text);

            isBeside
                &= !isUnreadable
                && !OutOfLine()
                    .IsMatch(text);

            isInside
                &= !isUnreadable
                && !InSentence()
                    .IsMatch(text);
        }

        return new TagFacts(
            isBeside,
            isInside,
            isKept);
    }

    [GeneratedRegex(
        """^value\s*=\s*\S""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ValueAttribute();

    [GeneratedRegex(
        "hidden|popover|style",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SpecialWord();

    [GeneratedRegex(
        """^(hidden|popover)(\s*=|$)""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UndisplayedAttribute();

    [GeneratedRegex(
        """^align\s*=\s*(["']?\s*(left|right)\s*["']?$|.*\uFFFC)""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Singleline)]
    private static partial Regex FloatingAttribute();

    [GeneratedRegex(
        """^xml:space(?!\s*=\s*["']?default["']?$)""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PreservedSpace();

    [GeneratedRegex(
        """^contenteditable\s*=.*plaintext-only|^style\s*=.*user-modify\s*:[^;]*plaintext-only""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Singleline)]
    private static partial Regex PlainTextEditor();

    [GeneratedRegex(
        """^style\s*=.*display\s*:\s*inline\s*(!|;|["']|$)""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Singleline)]
    private static partial Regex InlineTable();

    [GeneratedRegex(
        """^style\s*=""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StyleAttribute();

    // Strings that start with a property and hold no other string.
    [GeneratedRegex(
        """^@?\(?([^?"]*\?)?\s*(\$?"(?<text>\s*[a-z-]+\s*:[^"]*)"|\$?""|null|string\.Empty)(\s*:\s*(\$?"(?<text>\s*[a-z-]+\s*:[^"]*)"|\$?""|null|string\.Empty))?\s*\)?$""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ReadableStyle();

    // C#, an escape or a comment where a property stands.
    [GeneratedRegex("""^[^=]*=\s*["']?([^;]*;)*[^:;]*[\uFFFC\\]|/\*""")]
    private static partial Regex UnreadableStyle();

    [GeneratedRegex(
        """white-space\s*:(?!\s*(normal|nowrap)\s*(!|;|["']|$))|white-space-collapse\s*:(?!\s*collapse\b)""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DisplayedWhitespace();

    [GeneratedRegex(
        """display\s*:(?!\s*(block|flex|flow-root|grid|list-item|table)\s*(!|;|["']|$))|float\s*:(?!\s*none\b)|position\s*:(?!\s*(relative|static|sticky)\b)|[\s;"'=]all\s*:""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OutOfLine();

    [GeneratedRegex(
        """display\s*:(?!\s*(block|flex|flow-root|grid|list-item|table|none|inline-(block|flex|grid|table))\s*(!|;|["']|$))|[\s;"'=]all\s*:""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InSentence();

    [GeneratedRegex(
        "</(?<name>[^\\s<>/]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex EndTag();

    // A name nobody writes in brackets for something to fill in, or HTML's own declaration.
    [GeneratedRegex(
        """(?<!^[ \t]*///.*)<(!doctype\s+html|[a-z][a-z0-9]*\uFFFC|/?(blockquote|body|br|dd|div|dl|dt|h[1-6]|hr|html|li|ol|p|pre|span|svg|tbody|td|tfoot|th|thead|tr|ul)(?=[\s/>]|$))""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Multiline)]
    private static partial Regex HtmlTag();

    // A tag in a comment of C# (`/// <param name="x">`) is none.
    private static bool IsHtml(
        Match tag)
        => HtmlNames.IsKnown(
            tag
                .Groups["name"]
                .Value)
        && !tag
            .Groups["comment"]
            .Success;

    private static bool IsXml(
        string code,
        string page)
        => XmlStart()
            .IsMatch(page)
        || XmlLink()
            .IsMatch(page)
        || XmlCode()
            .IsMatch(code);

    // Its declaration, or a first tag HTML does not have.
    [GeneratedRegex(
        """^\s*<\?xml|^[^<]*(<[!?][^<>]*>[^<]*)*<(feed|gpx|kml|opml|plist|rss|sitemapindex|urlset|(?!vc:)[a-z][^\s<>/:]*:[^\s<>/]+|(?!html\b|math\b|svg\b)[a-z][^\s<>/]*\s([^<>]*\s)?xmlns\s*=\s*["'](?![^"']*xhtml)[^<>]*)(?=[\s/>])""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex XmlStart();

    // In HTML these two hold nothing.
    [GeneratedRegex(
        """<(link|source)\b[^<>]*(?<!/)>\s*[^\s<](?=.*</\1\s*>)""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Singleline)]
    private static partial Regex XmlLink();

    [GeneratedRegex(
        """\bContentType\s*=\s*"[^"]*(?<!\bxhtml\+)xml""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex XmlCode();

    // One with an attribute or a `/`, or an end tag.
    [GeneratedRegex(
        """(?<comment>^[ \t]*///.*)?<(/(?<name>[a-z][^\s<>/]*)\s*>|(?<name>[a-z][^\s<>/]*)(\s[^<>]*=|\s*/>))""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Multiline)]
    private static partial Regex KnownTag();

    // By the tokens of the C#, one space between two and no comment among them.
    private static bool SetsATypeOfText(
        string code)
    {
        if (!code.Contains(
            "type",
            StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tokens
            = string.Join(
                ' ',
                SyntaxFactory.ParseTokens(code)
                    .Select(static token => token.Text));

        var names
            = NamesIn(
                tokens,
                NameOfResponse());

        return SetType()
            .Matches(tokens)
            .Where(
                set => set
                    .Groups["name"]
                    .Value is "Response" or "Headers"
                    || names.Contains(
                        set
                            .Groups["name"]
                            .Value))
            .Any(
                static set => TypeOfText()
                    .IsMatch(
                        set
                            .Groups["value"]
                            .Value));
    }

    private static HashSet<string> NamesIn(
        string page,
        Regex tag)
        => tag
            .Matches(page)
            .Select(
                static match => match
                    .Groups["name"]
                    .Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(
        """(?<name>\w+) = (\w+ (! )?\. )*(Response|Headers) (! )?;""",
        RegexOptions.CultureInvariant)]
    private static partial Regex NameOfResponse();

    // `Response . ContentType =`, `Headers [ "Content-Type" ] =`, `Headers . Append ( "Content-Type" ,`.
    [GeneratedRegex(
        """\b(?<name>\w+) (! )?(\. ContentType (\?\?)?= |\[ ("content-type"|(\w+ \. )*ContentType) \] (\?\?)?= |\. (Add|Append|Set|TryAdd)(Header)? \( ("content-type"|(\w+ \. )*ContentType) , )(?<value>[^;]*)""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SetType();

    [GeneratedRegex(
        """["]\s*(?![^"/]*/[^";]*html)[\w.+*-]+/[\w.+*-]+|\bMediaTypeNames \. \w+ \. (?!\w*html)\w""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TypeOfText();

    [GeneratedRegex("Write|Render")]
    private static partial Regex WritingCode();
}
