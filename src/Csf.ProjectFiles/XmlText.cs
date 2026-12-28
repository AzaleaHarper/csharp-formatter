namespace Csf.ProjectFiles;

/// <summary>White space as XML has it: four characters, not every one Unicode calls a space.</summary>
internal static class XmlText
{
    private const string Blanks
        = " \t\r\n";

    public static bool IsBlank(
        char character)
        => Blanks.Contains(character);

    public static bool IsBlank(
        ReadOnlySpan<char> text)
        => !text.ContainsAnyExcept(Blanks);
}
