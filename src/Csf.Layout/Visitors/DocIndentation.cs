using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Indent factories for a level a visitor computes rather than knows.
/// </summary>
internal static class DocIndentation
{
    /// <summary>
    /// <paramref name="doc"/> indented by <paramref name="levels"/>: the doc itself at zero,
    /// so a continuation that shares its line's level adds no node.
    /// </summary>
    public static Doc Indented(
        int levels,
        Doc doc)
        => levels == 0
        ? doc
        : new DocIndent(
            levels,
            doc);

    /// <summary>
    /// <paramref name="doc"/> on the next line, one level in.
    /// </summary>
    public static Doc OnNextLineIn(
        Doc doc)
        => new DocIndent(
            1,
            new DocConcat(
                [
                    DocLine.Hard,
                    doc,
                ]));
}
