using Spectre.Console;

namespace Csf.Cli;

/// <summary>
/// Tokyo Night dark palette for the daemon TUI. Single source of truth — the
/// renderer must not reference raw colors, hex codes, or named Spectre.Console
/// colors (red/grey/etc) directly. Colors are exposed both as typed
/// <see cref="Color"/> values (for Spectre APIs like
/// <see cref="Table.BorderColor(Color)"/>) and via the <see cref="Tag"/> helper
/// for interpolated markup strings.
/// </summary>
internal static class TuiTheme
{
    public const string Close
        = "[/]";

    public static readonly Color Accent
        = new(
            0x7a,
            0xa2,
            0xf7);

    public static readonly Color Dim
        = new(
            0x56,
            0x5f,
            0x89);

    public static readonly Color Error
        = new(
            0xf7,
            0x76,
            0x8e);

    public static readonly Color Foreground
        = new(
            0xc0,
            0xca,
            0xf5);

    public static readonly Color Highlight
        = new(
            0x7d,
            0xcf,
            0xff);

    public static readonly Color Marker
        = new(
            0xff,
            0x9e,
            0x64);

    public static readonly Color Success
        = new(
            0x9e,
            0xce,
            0x6a);

    public static readonly Color TableBorder
        = new(
            0x41,
            0x48,
            0x68);

    public static readonly Color TableHeader
        = new(
            0xbb,
            0x9a,
            0xf7);

    public static readonly Color Warning
        = new(
            0xe0,
            0xaf,
            0x68);

    public static string Tag(
        Color color)
        => $"[#{color.R:x2}{color.G:x2}{color.B:x2}]";

    public static string Themed(
        Color color,
        string text)
        => $"{Tag(color)}{text}{Close}";
}
