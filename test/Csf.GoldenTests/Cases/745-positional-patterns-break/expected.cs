// A positional pattern of two or more items breaks as a tuple does in every position: `(`
// ends the line, one item per line, `)` hugging the last, a designation, a `when` clause
// and `=>` or `:` on that last line; a single item stays inline (spec § 3).
namespace Positional;

public class Shapes
{
    public string Describe(
        object o,
        (int, int) pair,
        (int, int)[] pairs)
    {
        if (o is (
            1,
            2))
        {
        }

        if (o is (
            1,
            2) t
            && t.Item1 > 0)
        {
        }

        if (o is Point(
            1,
            2) p
            && p.Ok)
        {
        }

        if (o is Point(
                1,
                2)
            {
                Label: "x",
            })
        {
        }

        if (o is Point(1))
        {
        }

        if (o is (
            (
                1,
                2),
            3))
        {
        }

        var ok
            = o is (
                1,
                2);

        var typed
            = o is Point(
                1,
                2);

        Use(
            o is (
                1,
                2));

        foreach (var (a, b) in pairs)
        {
        }

        switch (o)
        {
            case (
                1,
                2):
            {
                break;
            }
            case Point(
                1,
                2) q
                when q.Ok:
            {
                break;
            }
        }

        return o switch
        {
            (
                1,
                2) => "pair",
            Point(
                1,
                2) => "point",
            (
                3,
                4) => Make(
                    "poor",
                    1),
            Point(
                5,
                6) r
                when r.Ok
                => "ready",
            _ => "other",
        };
    }

    private static void Use(
        bool ok) { }

    private static string Make(
        string label,
        int count)
        => label;
}
