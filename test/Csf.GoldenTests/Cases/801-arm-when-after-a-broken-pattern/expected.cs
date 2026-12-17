// A switch-expression arm's `when` clause follows the rule a `case` label follows (spec § 3):
// after a pattern broken over lines it takes a line of its own one level in from the arm's
// first line, whatever its condition, and `=>` starts a line at that indent; after a
// one-line pattern an atom or pair condition stays on the pattern's line and a deeper one
// goes below.
public static class Arms
{
    public static string Describe(
        object o,
        bool ready)
    {
        return o switch
        {
            Point(
                5,
                6) r
                when r.Ok
                => "ready",
            Point(
                7,
                8) q
                when Check(
                    q)
                => "checked",
            State.Delayed
                or State.Lost
                or State.Returned
                when ready
                => "late",
            State.Delayed
                or State.Lost
                or State.Returned
                when Check(
                    o)
                => "very late",
            int n when n > 0 => "positive",
            int m
                when Check(
                    m)
                => "checked",
            _ => "other",
        };
    }

    private static bool Check(
        object o)
        => o is not null;

    public static string Label(
        object o,
        bool ready)
    {
        switch (o)
        {
            case Point(
                5,
                6) r
                when r.Ok:
            {
                return "ready";
            }
            case State.Delayed
                or State.Lost
                or State.Returned
                when ready:
            {
                return "late";
            }
            default:
            {
                return "other";
            }
        }
    }
}
