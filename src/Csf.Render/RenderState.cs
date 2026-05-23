using System.Text;

namespace Csf.Render;

/// <summary>Mutable walking state used by <see cref="DocRenderer"/> while rendering.</summary>
internal sealed class RenderState
{
    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

    public StringBuilder Output { get; }
        = new();

    public static string IndentString(
        int indentWidth,
        int level)
        => new(
            ' ',
            Math.Max(
                0,
                level * indentWidth));
}
