// A `case` label's positional and list items sit one level in from `case`; a property
// pattern's `{` sits at that level with its items one more in; after a pattern broken over
// lines the `when` clause takes its own line at the item level, the designation staying on the
// pattern's last line; after a one-line pattern it stays on the line when the condition is an
// atom or a pair (spec § 3).
namespace Labels;

public record Point(
    int X,
    int Y);

public class Sections
{
    public void Label(
        object o,
        bool ok)
    {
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
                when q.Y > 0:
            {
                break;
            }
            case Point(
                    3,
                    4)
                {
                    X: 3,
                }:
            {
                break;
            }
            case [
                1,
                2,
            ]:
            {
                break;
            }
            case [
                3,
                ..,
            ]
                when ok:
            {
                break;
            }
            case Point
                {
                    X: 1,
                } p
                when p.Y > 0:
            {
                break;
            }
            case null
                or Point
                {
                    X: 2,
                }:
            {
                break;
            }
            case not Point
                {
                    X: 3,
                }:
            {
                break;
            }
            case int n
                when Check(
                    n):
            {
                break;
            }
            case 2 or 3 when ok:
            {
                break;
            }
        }
    }

    private static bool Check(
        int n)
        => n > 0;
}
