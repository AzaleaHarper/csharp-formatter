// A collection expression after a pair's operator opens `[` on the line below, one level in
// from the statement, as it does after `=`, `return` and `is` (spec § 3); inside a header the
// block is indented from the keyword's line.
namespace Pairs;

public class Compare
{
    public bool Check(
        Order o)
    {
        var same
            = o.Tags ==
            [
                1,
                2,
            ];

        if (o.Tags ==
            [
                1,
                2,
            ])
        {
            return true;
        }

        if (!(o.Tags is
            [
                1,
                ..,
            ]))
        {
            return false;
        }

        Use(
            o.Tags ==
            [
                1,
                2,
            ]);

        var joined
            = o.Tags +
            [
                3,
            ];

        return o.Tags !=
            [
                1,
                2,
            ];
    }

    private static void Use(
        bool ok) { }
}
