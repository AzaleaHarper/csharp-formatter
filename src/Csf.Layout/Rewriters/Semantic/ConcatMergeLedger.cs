namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The concatenations <see cref="ConcatToInterpolationRewriter"/> merged into one
/// interpolated string while a file is formatted, and the merges it must not make (spec
/// § 12). A merged string must fit on its line: a merge whose line came out wider than
/// the line limit is excluded and the pass is formatted again, so the concatenation stays
/// and breaks before its <c>+</c> operators instead. A merge is named by the merged
/// string's text, which is the same however the concatenation was laid out, so an
/// exclusion holds in every later pass of the same file. One ledger serves one file's
/// format and is not safe for concurrent use.
/// </summary>
public sealed class ConcatMergeLedger
{
    private readonly HashSet<string> _excluded
        = new(
            StringComparer.Ordinal);

    private readonly List<string> _made
        = [];

    /// <summary>
    /// Excludes every merge recorded since the last call whose line in
    /// <paramref name="formatted"/> is longer than <paramref name="lineLimit"/>, then
    /// forgets the record. True when a merge was newly excluded, so the pass must be
    /// formatted again. A line is measured as the renderer measures it, a character to a
    /// column.
    /// </summary>
    public bool ExcludeMergesPastTheLimit(
        string formatted,
        int lineLimit)
    {
        if (_made.Count == 0)
        {
            return false;
        }

        var excludedAny
            = false;

        foreach (var merged in _made)
        {
            if (_excluded
                .Contains(
                    merged))
            {
                continue;
            }

            if (AnyLinePastTheLimit(
                formatted,
                lineLimit,
                merged))
            {
                _excluded
                    .Add(
                        merged);

                excludedAny
                    = true;
            }
        }

        _made
            .Clear();

        return excludedAny;
    }

    private static bool AnyLinePastTheLimit(
        string formatted,
        int lineLimit,
        string merged)
    {
        for (
            var at
                = formatted
                    .IndexOf(
                        merged,
                        StringComparison.Ordinal);
            at >= 0;
            at
                = formatted
                    .IndexOf(
                        merged,
                        at + merged.Length,
                        StringComparison.Ordinal))
        {
            var lineStart
                = formatted
                    .LastIndexOf(
                        '\n',
                        Math.Max(
                            at - 1,
                            0))
                + 1;

            var lineEnd
                = formatted
                    .IndexOf(
                        '\n',
                        at + merged.Length);

            var lineLength
                = (lineEnd < 0
                    ? formatted.Length
                    : lineEnd)
                - lineStart;

            if (lineLength > lineLimit)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the rewriter must keep the concatenation that would merge into <paramref name="merged"/>.</summary>
    public bool IsExcluded(
        string merged)
        => _excluded
            .Contains(
                merged);

    /// <summary>Notes that the rewriter merged a concatenation into <paramref name="merged"/>.</summary>
    public void Record(
        string merged)
        => _made
            .Add(
                merged);
}
