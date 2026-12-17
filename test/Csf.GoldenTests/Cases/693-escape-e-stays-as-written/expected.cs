// The `\e` escape (ESC, U+001B) is a character and string escape in its own right;
// it stays as written beside the older `\u001b` spelling.
namespace Terminal;

public static class Ansi
{
    public const string Bold
        = "\e[1m";

    public const string ClearScreenAndHome
        = "\e[2J\e[H\e[3J this sequence is long enough to pass the eighty column budget";

    public const char Escape
        = '\e';

    public const string Mixed
        = "\e[0m\t\"quoted\"\\path\u001b";

    public const string Reset
        = "\e[0m";

    public static bool IsEscape(
        char c)
        => c is '\e'
            or '\u001b';

    public static string Paint(
        int code,
        string text)
        => $"\e[{code}m{text}\e[0m";

    public static string Red(
        string text)
        => string
            .Concat(
                "\e[31m",
                text,
                Reset);
}
