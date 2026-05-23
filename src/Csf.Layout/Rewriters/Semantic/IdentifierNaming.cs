using System;
using System.Globalization;
using System.Text;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared identifier-casing helpers for the spec § 4.11 / § 4.12 naming rewrites.
/// </summary>
internal static class IdentifierNaming
{
    /// <summary>
    /// Lower-cases the first run of an identifier following the .NET acronym
    /// convention (spec § 4.11): a leading 2-letter acronym goes all-lower
    /// (<c>IPAddress</c> → <c>ipAddress</c>); a longer leading word lower-cases
    /// only its first letter (<c>HttpClient</c> → <c>httpClient</c>).
    /// </summary>
    public static string ToCamelCase(
        string pascalCase)
    {
        if (string.IsNullOrEmpty(pascalCase))
        {
            return pascalCase;
        }

        if (!char.IsUpper(
            pascalCase[0]))
        {
            return pascalCase;
        }

        var leadingUpperRun
            = LeadingUpperRunLength(
                pascalCase);

        // A run of >1 uppercase letters where the run is not the whole word ends
        // one letter early — the final upper letter starts the next word
        // (`HTTPClient` → `httpClient`, run = "HTTP", but "C" begins "Client").
        if (leadingUpperRun > 1
            && leadingUpperRun < pascalCase.Length)
        {
            leadingUpperRun--;
        }

        var stringBuilder
            = new StringBuilder(
                pascalCase
                    .Length);

        stringBuilder
            .Append(
                pascalCase[..leadingUpperRun]
                    .ToLower(
                        CultureInfo.InvariantCulture));

        stringBuilder
            .Append(
                pascalCase[leadingUpperRun..]);

        return stringBuilder
            .ToString();
    }

    private static int LeadingUpperRunLength(
        string text)
    {
        var length
            = 0;

        while (length < text.Length
            && char.IsUpper(text[length]))
        {
            length++;
        }

        return length;
    }

    /// <summary>
    /// Upper-cases the first letter of an identifier — used to PascalCase the
    /// stem of a member when prefixing it with <c>Is</c>/<c>Has</c>/etc.
    /// </summary>
    public static string ToPascalCase(
        string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return identifier;
        }

        return char.ToUpper(identifier[0], CultureInfo.InvariantCulture) + identifier[1..];
    }
}
