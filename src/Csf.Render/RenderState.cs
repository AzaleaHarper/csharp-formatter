using System.Text;
using Csf.Domain;

namespace Csf.Render;

/// <summary>Mutable walking state used by <see cref="DocRenderer"/> while rendering.</summary>
internal sealed class RenderState
{
    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

    public StringBuilder Output { get; }
        = new();

    public static string IndentString(
        IndentStyle indentStyle,
        int indentWidth,
        int level)
    {
        var clampedLevel
            = Math.Max(
                0,
                level);

        return indentStyle == IndentStyle.Tab
            ? new string(
                '\t',
                clampedLevel)
            : new string(
                ' ',
                clampedLevel * indentWidth);
    }
}
