// A hole is made on one line: a member csf chops in a kept concatenation (a
// value's member breaks below it) never carries that break into the hole of a
// later merge, so a merge that would run past the line is not made then either.
namespace Goldens.Strings;

public class Page
{
    private readonly Language _language
        = new();

    public string Html
        => "<html lang="
            + _language
                .Code
            + "><body><ul><li>a long piece of text</li></ul></body></html>";

    public string Title
        => $"lang {_language.Code} set";
}

public class Language
{
    public string Code { get; }
        = "en";
}
