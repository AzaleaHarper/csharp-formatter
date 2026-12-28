using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.Language.Syntax;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using CSharpFactory = Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using CSharpKind = Microsoft.CodeAnalysis.CSharp.SyntaxKind;
using RazorNode = Microsoft.AspNetCore.Razor.Language.Syntax.SyntaxNode;

namespace Csf.Razor;

/// <summary>
/// What an attribute looks like right in front of a <c>/&gt;</c>, which would be a part of a
/// value without quotes (csf's spec, section 13).
/// </summary>
internal sealed partial class TagEnds(
    string source)
{
    private readonly WrittenMarkup _markup
        = new(source);

    /// <summary>
    /// Whether a value without quotes may come to stand in front of the <c>/&gt;</c>, on any way
    /// through what the C# writes. One that is empty takes in the attribute behind it, and one
    /// that Razor leaves out, since its value is null, goes with the whitespace in front of it.
    /// </summary>
    public static bool MayTakeTheSlash(
        IEnumerable<ViewAttribute> attributes)
    {
        var ends
            = Ends.Closed;

        foreach (var attribute in attributes)
        {
            var written
                = attribute.BeforeSlash == attribute.Text
                ? Ends.Closed
                : IsCode(attribute)
                    || EmptyValue()
                        .IsMatch(attribute.Text)
                    ? Ends.InValue | Ends.BeforeValue
                    : Ends.InValue;

            if (ends.HasFlag(Ends.BeforeValue))
            {
                written
                    |= Ends.InValue;
            }

            ends
                = MayBeLeftOut(attribute)
                ? ends | written
                : written;
        }

        return ends != Ends.Closed;
    }

    [GeneratedRegex("""^[^=]*=\s*@(?!@)""")]
    private static partial Regex EmptyValue();

    // C# alone as the value, but for `data-*`, which Razor always writes.
    private static bool MayBeLeftOut(
        ViewAttribute attribute)
        => IsCode(attribute)
        || OnlyCode()
            .IsMatch(attribute.Text);

    private static bool IsCode(
        ViewAttribute attribute)
        => attribute.Name is null
        && attribute.Text[0] == '@';

    [GeneratedRegex("""^(?!data-)[^=]*=\s*["']?@(?!@)""")]
    private static partial Regex OnlyCode();

    /// <summary>
    /// The attribute with its value in quotes; null where quotes are not known to be safe.
    /// </summary>
    public string? Of(
        MarkupAttributeBlockSyntax attribute,
        string text)
    {
        if (attribute.ValueSuffix is not null)
        {
            return text;
        }

        if (attribute.Value is not { } value)
        {
            return null;
        }

        var written
            = value.ToString();

        return text.EndsWith(
            written,
            StringComparison.Ordinal)
            && !value
                .DescendantNodesAndSelf()
                .Any(IsUnsafe)
            ? $"{text[..^written.Length]}\"{written}\""
            : null;
    }

    /// <summary>
    /// An attribute and what is glued to it. To the parser a value without quotes ends at a
    /// <c>=</c> or a <c>'</c>, which are parts of it.
    /// </summary>
    public string? Of(
        ViewAttribute attribute,
        ViewAttribute next,
        RazorNode node)
        => attribute.BeforeSlash is not { } inFront
        ? null
        : inFront == attribute.Text
            ? next.BeforeSlash is null
                // `@(name)k=v`, `x-@(name)-k=v`: C# is a part of the name.
                || next.BeforeSlash != next.Text
                    && attribute is
                    {
                        Name: null,
                    }
                    && attribute
                        .Text
                        .Contains('@')
                ? null
                : $"{inFront}{next.BeforeSlash}"
            : node
                .DescendantNodesAndSelf()
                .Any(IsUnsafe)
                || HoldsGap(node)
                ? null
                : $"{inFront[..^1]}{next.Text}\"";

    private bool IsUnsafe(
        RazorNode node)
        => node switch
        {
            RazorCommentBlockSyntax
                or CSharpStatementLiteralSyntax
                or CSharpTemplateBlockSyntax => true,
            CSharpExpressionLiteralSyntax code => _markup.IsIn(code.ToString()),
            // To Razor `a@* b *@` is text, and `=b c` one part: a browser ends the value at the space.
            MarkupTextLiteralSyntax text => text
                .ToString()
                .Trim()
                .Any(
                    static character => character == '"'
                        || HtmlNames.IsWhitespace(character)),
            _ => false,
        };

    // `=b @c`: to the parser one part, to a browser two.
    private static bool HoldsGap(
        RazorNode node)
    {
        var end
            = node.Position
            + node
                .ToString()
                .TrimEnd()
                .Length;

        return node
            .DescendantNodes()
            .OfType<MarkupTextLiteralSyntax>()
            .Any(
                text => text.EndPosition < end
                    && text.ToString() is
                    [
                        ..,
                        var last,
                    ]
                    && HtmlNames.IsWhitespace(last));
    }

    /// <summary>
    /// C# among the attributes: null where a string in it may end in a value without quotes.
    /// </summary>
    public static string? Of(
        RazorNode node,
        string text)
        => node is not RazorCommentBlockSyntax
        && (text.Contains('<')
            ? [
                text,
            ]
            : Strings(text))
            .Any(
                words => OpenValue()
                    .IsMatch(
                        IsRaw(text)
                            ? WholeAttribute()
                                .Replace(
                                    words,
                                    " ")
                            : words))
        ? null
        : text;

    private static IEnumerable<string> Strings(
        string code)
        => CSharpFactory.ParseExpression(
            code.TrimStart('@'))
            .DescendantNodesAndSelf()
            .Select(
                static node => node switch
                {
                    LiteralExpressionSyntax
                    {
                        RawKind: (int)CSharpKind.StringLiteralExpression,
                    } literal => literal
                        .Token
                        .ValueText,
                    InterpolatedStringExpressionSyntax text => string.Concat(
                        text
                            .Contents
                            .Select(
                                static part => part is InterpolatedStringTextSyntax words
                                    ? words
                                        .TextToken
                                        .ValueText
                                    : ViewAttribute.Code
                                        .ToString())),
                    _ => "",
                });

    [GeneratedRegex("""[^\s=!<>"'(]\s*=(?![=>])""")]
    private static partial Regex OpenValue();

    // What Razor encodes has no quote that ends a value.
    private static bool IsRaw(
        string code)
        => code.Contains('<')
        || code.Contains(
            ".Raw(",
            StringComparison.Ordinal)
        || code.Contains(
            "HtmlString",
            StringComparison.Ordinal);

    [GeneratedRegex("""[^\s=<>"']+=("[^"]*"|'[^']*')""")]
    private static partial Regex WholeAttribute();

    // Where the text of a tag may end so far, for a browser.
    [Flags]
    private enum Ends
    {
        None = 0,
        Closed = 1,
        InValue = 2,
        BeforeValue = 4,
    }
}
