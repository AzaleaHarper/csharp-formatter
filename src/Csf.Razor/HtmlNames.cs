using System.Collections.Frozen;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.Language.Legacy;

namespace Csf.Razor;

/// <summary>What HTML itself says about an element, by its name, and about whitespace.</summary>
internal static partial class HtmlNames
{
    // The elements the HTML standard's own style sheet displays as a block, a list item or a
    // part of a table, in the line of the page: the browser starts a line for them, so
    // whitespace beside them is dropped. An element whose content must keep its whitespace is
    // not here, nor one that is not displayed, since a gap beside a `script` in a sentence shows;
    // so does one beside a `dialog` that is not open. A browser from before 2023 does not know
    // `search`.
    private static readonly FrozenSet<string> Block
        = Set(
            """
            address article aside blockquote body caption center col colgroup dd details
            dir div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 head header
            hgroup hr html legend li main menu nav ol optgroup option p section summary
            table tbody td tfoot th thead title tr ul
            """);

    // The elements a page of HTML has, those the standard has dropped as well.
    private static readonly FrozenSet<string> Known
        = Set(
            """
            a abbr acronym address applet area article aside audio b base basefont bdi bdo bgsound
            big blink blockquote body br button canvas caption center cite code col colgroup data
            datalist dd del details dialog dir div dl dt em embed fieldset figcaption figure
            font footer form frame frameset h1 h2 h3 h4 h5 h6 head header hgroup hr html i iframe
            img input ins kbd label legend li link listing main map mark marquee menu meta meter
            nav nobr noembed noframes noscript object ol optgroup option output p param picture
            plaintext pre progress q rp rt ruby s samp script search section select slot small
            source span strike strong style sub summary sup table tbody td template textarea
            tfoot th thead time title tr track tt u ul var video wbr xmp

            math svg

            cache component environment partial
            """);

    // No word a mail or a manual would put between `<` and `>` for something to fill in.
    private static readonly FrozenSet<string> Unmistakable
        = Set(
            """
            blockquote body br dd div dl dt h1 h2 h3 h4 h5 h6 hr html li ol p pre span svg tbody td
            tfoot th thead tr ul
            """);

    // Of `iframe`, `noembed` and `noframes` a browser reads the content as text.
    private static readonly FrozenSet<string> Verbatim
        = Set(
            """
            iframe listing noembed noframes plaintext pre script style textarea xmp
            """);

    /// <summary>
    /// Whitespace beside its tags is never displayed, as far as its name says: its own
    /// attributes may say otherwise (<see cref="ElementWhitespace"/>).
    /// </summary>
    public static bool IsBlock(
        string name)
        => Block.Contains(name);

    /// <summary>The same of whitespace just inside its tags.</summary>
    public static bool IsBlockInside(
        string name)
        => IsBlock(name)
        || name.Equals(
            "dialog",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name of an element of HTML, a custom one, a tag helper of ASP.NET Core or a view
    /// component. <c>&lt;https://...&gt;</c>, <c>&lt;name@host&gt;</c> and <c>List&lt;T&gt;</c>
    /// have none.
    /// </summary>
    public static bool IsKnown(
        string name)
        => Known.Contains(name)
        || name.Contains(
            '-',
            StringComparison.Ordinal)
            && name.All(
                static character => char.IsAsciiLetterOrDigit(character)
                    || character is '-'
                        or ':'
                        or '.'
                        or '_')
        || name.StartsWith(
            "vc:",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>An element of HTML even where nothing but its bare start tag stands.</summary>
    public static bool IsUnmistakable(
        string name)
        => Unmistakable.Contains(name);

    /// <summary>
    /// Whether a browser drops a line break between two characters, as it does between two of
    /// Chinese or Japanese, where a space would show.
    /// </summary>
    public static bool JoinsOverALineBreak(
        char before,
        char after)
        => before == ZeroWidthSpace
        || after == ZeroWidthSpace
        || IsWide(before)
            && IsWide(after);

    /// <summary>
    /// The first or last character of a word as a browser reads it: <c>&amp;#8203;</c> and
    /// <c>&amp;ZeroWidthSpace;</c> are one character.
    /// </summary>
    public static char EdgeOf(
        bool isLast,
        string word)
    {
        var reference
            = isLast
            ? LastReference()
                .Match(word)
            : FirstReference()
                .Match(word);

        if (!reference.Success)
        {
            return isLast
                ? word[^1]
                : word[0];
        }

        if (reference
            .Groups["name"]
            .Success)
        {
            return ZeroWidthSpace;
        }

        var text
            = WebUtility.HtmlDecode(reference.Value);

        return isLast
            ? text[^1]
            : text[0];
    }

    public const char ZeroWidthSpace
        = '\u200B';

    // The names HTML gives the character are these five; .NET knows none of them.
    [GeneratedRegex(
        "^&(#[0-9]+|#[xX][0-9a-fA-F]+|(?<name>ZeroWidthSpace|Negative(VeryThin|Thin|Medium|Thick)Space));")]
    private static partial Regex FirstReference();

    [GeneratedRegex(
        "&(#[0-9]+|#[xX][0-9a-fA-F]+|(?<name>ZeroWidthSpace|Negative(VeryThin|Thin|Medium|Thick)Space));$")]
    private static partial Regex LastReference();

    // Half of a character that takes two counts for all of it.
    private static bool IsWide(
        char character)
        => character is (>= '\u2E80' and <= '\u9FFF')
        or (>= '\uF900' and <= '\uFAFF')
        or (>= '\uFF00' and <= '\uFFEF')
        or (>= '\uD83C' and <= '\uD83E')
        or (>= '\uD840' and <= '\uD8FF')
        or (>= '\uDC00' and <= '\uDFFF');

    /// <summary>Its content is kept byte for byte: whitespace there is content, or code.</summary>
    public static bool IsVerbatim(
        string name)
        => Verbatim.Contains(name);

    /// <summary>It has no content and no end tag.</summary>
    public static bool IsVoid(
        string name)
        => ParserHelpers.VoidElements
            .Contains(name);

    /// <summary>The characters HTML collapses; a non-breaking space is not one.</summary>
    public static bool IsWhitespace(
        char character)
        => character is ' '
        or '\t'
        or '\n'
        or '\r'
        or '\f';

    /// <summary>
    /// The last start tag in <paramref name="text"/> of an element whose content is kept, by its
    /// name or a <c>white-space</c> in its <c>style</c>, if its end tag does not follow.
    /// </summary>
    public static (string Name, int Position)? OpenVerbatimTag(
        string text)
        => StyledTag()
            .Match(text) is
        {
            Success: true,
        } styled
        ? (styled
               .Groups["name"]
               .Value,
           styled.Index)
        : VerbatimTag()
            .Matches(text)
            .LastOrDefault() is
        {
            Groups: [
                _,

                {
                    Length: 0,
                },
                var name,
            ],
        } tag
            ? (name.Value,
               tag.Index)
            : null;

    [GeneratedRegex(
        @"<(/?)(iframe|listing|noembed|noframes|plaintext|pre|script|style|textarea|xmp)(?=[\s/>]|$)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex VerbatimTag();

    [GeneratedRegex(
        """<(?<name>[a-z][\w:-]*)\s[^<>]*white-space\s*:(?!\s*(normal|nowrap)\b)(?!.*</\k<name>\b)""",
        RegexOptions.CultureInvariant
            | RegexOptions.IgnoreCase
            | RegexOptions.Singleline)]
    private static partial Regex StyledTag();

    private static FrozenSet<string> Set(
        string names)
        => names
            .Split(
                [
                    ' ',
                    '\n',
                    '\r',
                ],
                StringSplitOptions.RemoveEmptyEntries)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
