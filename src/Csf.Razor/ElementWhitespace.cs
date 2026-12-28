using System.Collections.Immutable;
using System.Net;

namespace Csf.Razor;

/// <summary>
/// What csf may do with the whitespace of an element, by its name and by what its start tag
/// says itself. A style sheet or a script may say otherwise, which no view shows.
/// </summary>
/// <param name="IsBlock">Whitespace may be added beside its tags.</param>
/// <param name="IsBlockInside">Whitespace may be added just inside its tags.</param>
/// <param name="KeepsContent">
/// Its content stays as it is written: whitespace in it is displayed, or read by a tag helper.
/// </param>
internal readonly record struct ElementWhitespace(
    bool IsBlock,
    bool IsBlockInside,
    bool KeepsContent)
{
    /// <summary>
    /// <paramref name="isForeign"/> says that the element stands in an <c>svg</c> or a
    /// <c>math</c>, where the names of HTML mean nothing.
    /// </summary>
    public static ElementWhitespace Of(
        string name,
        ImmutableArray<ViewAttribute> attributes,
        bool isForeign)
    {
        ElementWhitespace whitespace
            = new(
                IsBlock: !isForeign
                    && HtmlNames.IsBlock(name),
                IsBlockInside: !isForeign
                    && HtmlNames.IsBlockInside(name),
                KeepsContent: HtmlNames.IsVerbatim(name)
                    || IsComparedAsWritten(
                        attributes,
                        name));

        foreach (var attribute in attributes)
        {
            whitespace
                = whitespace.With(
                    attribute,
                    name);
        }

        return whitespace;
    }

    // `<select asp-for>` marks the option whose value is the model's; without a `value` that is
    // the option's content, character by character.
    private static bool IsComparedAsWritten(
        ImmutableArray<ViewAttribute> attributes,
        string name)
        => name.Equals(
            "option",
            StringComparison.OrdinalIgnoreCase)
        && !attributes.Any(
            static attribute => Is(
                attribute,
                "value")
                && attribute.Value is not null);

    private ElementWhitespace With(
        ViewAttribute attribute,
        string element)
    {
        // HTML's old way to let a table float.
        if (Is(
            attribute,
            "align")
            && element.Equals(
                "table",
                StringComparison.OrdinalIgnoreCase)
            && (attribute
                .Text
                .Contains('@')
                || attribute.Value
                    ?.Trim()
                    .ToUpperInvariant() is "LEFT" or "RIGHT"))
        {
            return this with
            {
                IsBlock = false,
            };
        }

        // C# that writes an attribute, whose name the view does not say: only what its own text
        // tells is known.
        bool MayWrite(
            string name)
            => attribute.Name is null
            && attribute
                .Text
                .Contains(
                    name,
                    StringComparison.OrdinalIgnoreCase);

        if (Is(
            attribute,
            "hidden")
            || Is(
                attribute,
                "popover")
            || MayWrite("hidden")
            || MayWrite("popover"))
        {
            return this with
            {
                IsBlock = false,
            };
        }

        if (MayWrite("style"))
        {
            return new ElementWhitespace(
                IsBlock: false,
                IsBlockInside: false,
                KeepsContent: true);
        }

        if (Is(
            attribute,
            "xml:space"))
        {
            return this with
            {
                KeepsContent
                    = KeepsContent
                    || attribute.Value != "default",
            };
        }

        // A browser displays every space of it, since the reader may type more.
        if (Is(
            attribute,
            "contenteditable")
            && attribute.Value?.Contains(
                "plaintext-only",
                StringComparison.OrdinalIgnoreCase)
                == true)
        {
            return this with
            {
                KeepsContent = true,
            };
        }

        return Is(
            attribute,
            "style")
            ? WithStyle(
                attribute.Value ?? "",
                element)
            : this;
    }

    private static bool Is(
        ViewAttribute attribute,
        string name)
        => name.Equals(
            attribute.Name,
            StringComparison.OrdinalIgnoreCase);

    private ElementWhitespace WithStyle(
        string style,
        string element)
    {
        var whitespace
            = this;

        foreach (var declaration in WebUtility.HtmlDecode(style)
            .Split(';'))
        {
            var colon
                = declaration.IndexOf(
                    ':',
                    StringComparison.Ordinal);

            var property
                = (colon < 0
                    ? declaration
                    : declaration[..colon])
                    .Trim()
                    .ToLowerInvariant();

            // C# where a property stands, an escape, a comment: it may be any of those below.
            if (property.Contains(
                ViewAttribute.Code,
                StringComparison.Ordinal)
                || property.Contains(
                    '\\',
                    StringComparison.Ordinal)
                || property.Contains(
                    "/*",
                    StringComparison.Ordinal))
            {
                return new ElementWhitespace(
                    IsBlock: false,
                    IsBlockInside: false,
                    KeepsContent: true);
            }

            var value
                = declaration[
                    (colon + 1)..]
                    .Replace(
                        "!important",
                        "",
                        StringComparison.OrdinalIgnoreCase)
                    .Trim()
                    .ToLowerInvariant();

            whitespace
                = property switch
                {
                    "white-space" => whitespace with
                    {
                        KeepsContent
                            = whitespace.KeepsContent
                            || value is not ("normal" or "nowrap"),
                    },
                    "white-space-collapse" => whitespace with
                    {
                        KeepsContent
                            = whitespace.KeepsContent
                            || value != "collapse",
                    },
                    "-webkit-user-modify" => whitespace with
                    {
                        KeepsContent
                            = whitespace.KeepsContent
                            || value.Contains(
                                "plaintext-only",
                                StringComparison.Ordinal),
                    },
                    // Its rows are in the sentence as well.
                    "display"
                        when value == "inline"
                            && element.Equals(
                                "table",
                                StringComparison.OrdinalIgnoreCase)
                        => new ElementWhitespace(
                            IsBlock: false,
                            IsBlockInside: false,
                            KeepsContent: true),
                    // Out of the line of the page the text on both sides is one sentence.
                    "float" when value != "none" => whitespace with
                    {
                        IsBlock = false,
                    },
                    "position"
                        when value is not ("relative"
                            or "static"
                            or "sticky")
                        => whitespace with
                        {
                            IsBlock = false,
                        },
                    "display"
                        when value is not ("block"
                            or "flex"
                            or "flow-root"
                            or "grid"
                            or "list-item"
                            or "table")
                        => whitespace with
                        {
                            IsBlock = false,
                            IsBlockInside
                                = whitespace.IsBlockInside
                                && value is "inline-block"
                                    or "inline-flex"
                                    or "inline-grid"
                                    or "inline-table"
                                    or "none",
                        },
                    "all" => new ElementWhitespace(
                        IsBlock: false,
                        IsBlockInside: false,
                        whitespace.KeepsContent),
                    _ => whitespace,
                };
        }

        return whitespace;
    }
}
