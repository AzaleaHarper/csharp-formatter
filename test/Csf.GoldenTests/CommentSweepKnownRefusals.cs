using System.Globalization;
using System.Text;

namespace Csf.GoldenTests;

/// <summary>
/// The list beside the comment-placement sweep (<see cref="CommentSweepTests"/>): the
/// placements csf is known to refuse, in <c>comment-sweep-known-refusals.txt</c>.
/// </summary>
/// <remarks>
/// One line per golden case and comment kind, <c>case block|line gaps</c>, the gaps as
/// ascending numbers and <c>first-last</c> runs. <c>#</c> starts a comment line. The file
/// carries no count of its entries: two changes of different cases then never touch the
/// same line.
/// </remarks>
internal sealed class CommentSweepKnownRefusals
{
    public const string FileName
        = "comment-sweep-known-refusals.txt";

    private const string Header
        = """
            # The placements csf is known to refuse in the comment-placement sweep
            # (CommentSweepTests): one comment written into one gap between two tokens of a
            # golden case's input.cs.
            #
            # This list may only shrink. A refusal that is not here fails the sweep; so does
            # an entry that no longer refuses, which is then taken out:
            #   CSF_COMMENT_SWEEP=full CSF_COMMENT_SWEEP_UPDATE=shrink dotnet test test/Csf.GoldenTests
            # Entries are added only for a new golden case, never to let a regression through:
            #   CSF_COMMENT_SWEEP=full CSF_COMMENT_SWEEP_CASES=<case> CSF_COMMENT_SWEEP_UPDATE=grow dotnet test test/Csf.GoldenTests
            #
            # A line: the case, the comment (block = /* c */, line = // c with the rest of the
            # line moved down), and the gaps: the index, in Roslyn's token list of input.cs,
            # of the token the comment follows.

            """;

    private readonly SortedDictionary<
        (string Case, SweepComment Comment),
        SortedSet<int>>
            _gaps;

    private CommentSweepKnownRefusals(
        SortedDictionary<(string Case, SweepComment Comment), SortedSet<int>> gaps)
    {
        _gaps
            = gaps;
    }

    public int Count
        => _gaps
            .Values
            .Sum(gaps => gaps.Count);

    public IEnumerable<(string Case, SweepComment Comment, int Gap)> Entries
        => _gaps.SelectMany(
            pair => pair
                .Value
                .Select(
                    gap => (pair
                                .Key
                                .Case,
                            pair
                                .Key
                                .Comment,
                            gap)));

    public bool Contains(
        string caseName,
        SweepComment comment,
        int gap)
        => _gaps.TryGetValue(
            (caseName,
             comment),
            out var gaps)
        && gaps.Contains(gap);

    /// <summary>
    /// The list as the file holds it: <see cref="Parse"/> reads it back to the same entries.
    /// </summary>
    public string Format()
    {
        StringBuilder text
            = new(Header);

        foreach (var (key, gaps) in _gaps)
        {
            if (gaps.Count == 0)
            {
                continue;
            }

            text.Append(
                CultureInfo.InvariantCulture,
                $"{key.Case} {(key.Comment == SweepComment.Block ? "block" : "line")}");

            foreach (var (first, last) in RunsOf(gaps))
            {
                text.Append(
                    CultureInfo.InvariantCulture,
                    $" {first}");

                if (last != first)
                {
                    text.Append(
                        CultureInfo.InvariantCulture,
                        $"-{last}");
                }
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    private static IEnumerable<(int First, int Last)> RunsOf(
        SortedSet<int> gaps)
    {
        int? first
            = null;

        var last
            = 0;

        foreach (var gap in gaps)
        {
            if (first is null)
            {
                first
                    = gap;
            }
            else if (gap
                != last + 1)
            {
                yield return (first.Value,
                              last);

                first
                    = gap;
            }

            last
                = gap;
        }

        if (first is not null)
        {
            yield return (first.Value,
                          last);
        }
    }

    public static CommentSweepKnownRefusals Of(
        IEnumerable<(string Case, SweepComment Comment, int Gap)> entries)
    {
        SortedDictionary<(string Case, SweepComment Comment), SortedSet<int>>
            gaps
                = new(KeyOrder.Instance);

        foreach (var (caseName, comment, gap) in entries)
        {
            if (!gaps.TryGetValue(
                (caseName,
                 comment),
                out var set))
            {
                set
                    = [];

                gaps[(caseName,
                      comment)]
                    = set;
            }

            set.Add(gap);
        }

        return new CommentSweepKnownRefusals(gaps);
    }

    /// <summary>
    /// The entries of <paramref name="cases"/> alone: what a sweep of those cases is
    /// compared with.
    /// </summary>
    public CommentSweepKnownRefusals OfCases(
        IReadOnlyList<string> cases)
        => Of(
            Entries.Where(
                entry => cases.Contains(entry.Case)));

    /// <summary>
    /// Reads the list; a line it cannot read or an entry given twice throws
    /// <see cref="FormatException"/>.
    /// </summary>
    public static CommentSweepKnownRefusals Parse(
        string text)
    {
        List<(string Case, SweepComment Comment, int Gap)> entries
            = [];

        foreach (var rawLine in text.Split('\n'))
        {
            var line
                = rawLine.Trim();

            if (line.Length == 0
                || line.StartsWith('#'))
            {
                continue;
            }

            var fields
                = line.Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries);

            if (fields.Length < 3)
            {
                throw new FormatException(
                    $"{FileName}: cannot read the line '{line}'");
            }

            var comment
                = fields[1] switch
                {
                    "block" => SweepComment.Block,
                    "line" => SweepComment.Line,
                    _ => throw new FormatException(
                        $"{FileName}: '{fields[1]}' is neither block nor line in '{line}'"),
                };

            foreach (var run in fields.Skip(2))
            {
                foreach (var gap in GapsOf(
                    line,
                    run))
                {
                    entries.Add(
                        (fields[0],
                         comment,
                         gap));
                }
            }
        }

        var known
            = Of(entries);

        if (known.Count != entries.Count)
        {
            throw new FormatException($"{FileName}: an entry is listed twice");
        }

        return known;
    }

    private static IEnumerable<int> GapsOf(
        string line,
        string run)
    {
        var ends
            = run.Split('-');

        if (ends.Length is 1 or 2
            && int.TryParse(
                ends[0],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var first)
            && int.TryParse(
                ends[^1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var last)
            && first <= last)
        {
            return Enumerable.Range(
                first,
                last - first
                    + 1);
        }

        throw new FormatException(
            $"{FileName}: cannot read the gaps '{run}' in '{line}'");
    }

    // Ordinal by case name, block before line: the file's order does not depend on the
    // machine's culture.
    private sealed class KeyOrder
        : IComparer<(string Case, SweepComment Comment)>
    {
        public static readonly KeyOrder Instance
            = new();

        public int Compare(
            (string Case, SweepComment Comment) x,
            (string Case, SweepComment Comment) y)
        {
            var byCase
                = string.CompareOrdinal(
                    x.Case,
                    y.Case);

            return byCase != 0
                ? byCase
                : x
                    .Comment
                    .CompareTo(y.Comment);
        }
    }
}
