using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared constants and small Doc factories used by multiple visitors. Today this is
/// the bare-newline "blank line" workaround used by both <see cref="TypeVisitor"/>
/// (inter-member blank per spec § 4.8) and <see cref="BlockVisitor"/> (around
/// control-transfer per spec § 4.8).
/// </summary>
/// <remarks>
/// The renderer currently has no first-class blank-line primitive; emitting a hard
/// line at zero indent requires an outdent larger than any plausible nesting depth so
/// the renderer's <see cref="Csf.Render.RenderState.IndentString"/> clamp produces an
/// empty indent string. Task 23 (blank-line normalizer) replaces this with a proper
/// <c>DocBlankLine</c> primitive; until then, sharing the workaround keeps the two
/// call sites in lockstep.
/// </remarks>
internal static class LayoutConstants
{
    /// <summary>
    /// Outdent depth used to render a "bare newline" blank line. Any value larger than
    /// the maximum nesting depth a type can reach in real code suffices; the renderer
    /// clamps the rendered indent to zero.
    /// </summary>
    private const int BlankLineOutdent = 1024;

    /// <summary>
    /// A "bare newline" blank line: a hard line emitted at clamped-zero indent.
    /// </summary>
    public static Doc BlankLine()
        => new DocOutdent(BlankLineOutdent, new DocLine(LineMode.Hard));
}
