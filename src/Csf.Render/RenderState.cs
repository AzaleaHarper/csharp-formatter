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

    /// <summary>
    /// The <see cref="Output"/> positions of the newlines inside a text of its own: a
    /// verbatim, raw or multi-line interpolated string's content, or disabled text, which no
    /// text pass may touch.
    /// </summary>
    public List<int> VerbatimNewlines { get; }
        = new();
}
