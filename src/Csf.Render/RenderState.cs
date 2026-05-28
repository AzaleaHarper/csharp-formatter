using System.Text;

namespace Csf.Render;

/// <summary>
/// Mutable walking state used by <see cref="DocRenderer"/> while rendering. Indent
/// strings — historically a static helper here — are now owned by the renderer
/// instance via <see cref="DocRenderer.IndentStringFor"/>, where they can be cached
/// against the resolved <c>(IndentStyle, indentWidth)</c> of the file being rendered.
/// </summary>
internal sealed class RenderState
{
    public int CurrentColumn { get; set; }

    public int CurrentIndentLevel { get; set; }

    public StringBuilder Output { get; }
        = new();
}
